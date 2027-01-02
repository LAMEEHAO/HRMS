using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

/// <summary>
/// The rights a signed-in user holds on one module, unioned across every user
/// group they belong to. For a system account every right the module supports
/// is granted (see <see cref="NavigationOptions.SystemAccountRoleCodes"/>).
/// </summary>
public sealed record ModuleAccess(
    long ModuleId,
    string ModuleCode,
    string ModuleName,
    string RouteSlug,
    string GroupTitle,
    bool CanCreate,
    bool CanEdit,
    bool CanDelete,
    bool CanApprove,
    bool CanExport,
    bool CanViewSensitive,
    string DataScope = "COMPANY",
    bool IsSystemAccount = false)
{
    // Employee List loads saved Create grants even when system access supplies CanCreate.
    public bool HasSavedCreate { get; init; }
    public IReadOnlySet<string> AllowedActions { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public bool CanDo(string actionCode) => IsSystemAccount || AllowedActions.Contains(actionCode);
}

/// <summary>
/// Lets Access Right Setup drop the cached menus the moment it changes a grant.
/// Without this, an edit takes up to Navigation:CacheSeconds to show up, which makes
/// the feature look broken while you are testing it.
/// Implemented as a version stamp folded into the cache key rather than by removing
/// entries, so one bump invalidates every role at once without tracking keys.
/// </summary>
public interface INavigationCacheSignal
{
    long Version { get; }
    void Invalidate();
}

public sealed class NavigationCacheSignal : INavigationCacheSignal
{
    private long _version;

    public long Version => Interlocked.Read(ref _version);

    public void Invalidate() => Interlocked.Increment(ref _version);
}

public interface INavigationPermissionService
{
    /// <summary>True when the sidebar is being built from role_module_permissions.</summary>
    bool IsDatabaseDriven { get; }

    /// <summary>
    /// The dashboard definition for the signed-in user. Every user group, built-in
    /// or custom, gets the same generic shell (slug derived from the role code, name
    /// from the role_name claim). Navigation groups come from the database when the
    /// database-driven flag is on and are empty otherwise.
    /// </summary>
    Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>
    /// The user's rights on one page, or null when they cannot view it. Used to stop
    /// a hidden page being reached by typing its URL.
    /// </summary>
    Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? moduleSlug, CancellationToken cancellationToken = default);

    /// <summary>
    /// True when the signed-in user is a system account: a currently valid
    /// user_roles membership in one of Navigation:SystemAccountRoleCodes. The role
    /// claim never counts. Fails closed (false) when membership cannot be read.
    /// Memoized for the current request in HttpContext.Items, keyed by user id (the
    /// result depends on nothing else); a failed read is not memoized.
    /// </summary>
    Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>
    /// The user's effective access keyed by module id, computed by exactly the same
    /// snapshot as the sidebar and <see cref="GetModuleAccessAsync"/>: every active module
    /// the user may view in the session workspace (GROUP modules and modules without a
    /// route slug included), with each right already ANDed with the module's supports_*
    /// and is_sensitive flags. Null when the snapshot cannot be built (no company, no
    /// membership, or a failed query). Used by <see cref="UserGroupGrantService"/>.
    /// </summary>
    Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default);

    /// <summary>True when the group code is one of the configured system-account groups.</summary>
    bool IsSystemRoleCode(string? roleCode);

    /// <summary>The configured system-account group codes.</summary>
    IReadOnlyList<string> SystemRoleCodes { get; }
}

public sealed class NavigationPermissionService(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IMemoryCache cache,
    INavigationCacheSignal cacheSignal,
    IOptions<NavigationOptions> navigationOptions,
    ILogger<NavigationPermissionService> logger,
    IHttpContextAccessor? httpContextAccessor = null,
    ICompanyTimeService? companyTime = null) : INavigationPermissionService
{
    /// <summary>HttpContext.Items key prefix for the per-request system-account result (bool), followed by the user id.</summary>
    public const string SystemAccountItemKeyPrefix = "hrms:system-account:";

    private readonly NavigationOptions _options = navigationOptions.Value;

    public bool IsDatabaseDriven => db.CompanyAuthorizationEnabled || _options.DatabaseDriven;

    public IReadOnlyList<string> SystemRoleCodes => db.CompanyAuthorizationEnabled ? [] : _options.EffectiveSystemAccountRoleCodes;

    public bool IsSystemRoleCode(string? roleCode) =>
        !string.IsNullOrWhiteSpace(roleCode)
        && SystemRoleCodes.Any(code => string.Equals(code, roleCode.Trim(), StringComparison.OrdinalIgnoreCase));

    public async Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
        if (db.CompanyAuthorizationEnabled) return false;
        // Only a valid membership row can make a system account, so the answer depends on
        // the user id alone. Without a numeric id there is nothing to look up.
        if (!long.TryParse(
                user.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            return false;
        }

        var items = httpContextAccessor?.HttpContext?.Items;
        var itemKey = SystemAccountItemKeyPrefix + userId.ToString(CultureInfo.InvariantCulture);
        if (items is not null && items.TryGetValue(itemKey, out var cached) && cached is bool known) return known;

        try
        {
            var roleCode = user.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
            var isSystemAccount = (await ResolveMembershipAsync(user, roleCode, cancellationToken)).IsSystemAccount;
            if (items is not null) items[itemKey] = isSystemAccount;
            return isSystemAccount;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: an unreadable membership never grants system-account rights.
            logger.LogError(ex, "Failed to resolve system-account membership.");
            return false;
        }
    }

    public async Task<RoleDashboardDefinition?> GetDefinitionAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var roleCode = user.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        // Every group - built-in or custom - gets the same generic shell. Its menu
        // comes only from the database below; nothing is hardcoded per group.
        var fallback = catalog.FindByRoleCode(roleCode);
        if (fallback is null) return null;

        var claimedRoleName = user.FindFirstValue("role_name");
        if (!string.IsNullOrWhiteSpace(claimedRoleName))
        {
            fallback = fallback with { RoleName = claimedRoleName.Trim() };
        }

        if (!_options.DatabaseDriven) return fallback;

        var snapshot = await GetSnapshotAsync(user, roleCode, cancellationToken);

        // A system-account claim without a snapshot means the membership behind it is
        // gone (a real system account always gets one). Never show the built-in
        // System Developer / Super Admin menu from the claim alone.
        if (snapshot is null && IsSystemRoleCode(roleCode))
        {
            logger.LogWarning("Role claim {RoleCode} is not backed by a current membership; rendering an empty sidebar.", roleCode);
            return fallback with { Groups = [] };
        }

        // No permission data to read (failed query or unmigrated table). There is no
        // built-in menu to fall back to, so the sidebar stays empty (fail closed).
        if (snapshot is null || !snapshot.HasAnyGrant)
        {
            logger.LogWarning(
                "No navigation permissions found for role {RoleCode}; rendering an empty sidebar. "
                + "Run Database/006_NavigationPermissions.sql if this is unexpected.",
                roleCode);
            return fallback;
        }

        // Rows exist, so whatever they say is the answer - including "nothing".
        // Revoking every module deliberately must produce an empty sidebar, otherwise
        // Access Right Setup cannot be tested or trusted. The Dashboard link is
        // rendered by the layout itself, so the user is never stranded.
        if (snapshot.Groups.Count == 0 && snapshot.TopLevelItems.Count == 0)
        {
            logger.LogInformation(
                "Role {RoleCode} has permission rows but no viewable page; rendering an empty sidebar.",
                roleCode);
        }

        return fallback with { Groups = snapshot.Groups, TopLevelItems = snapshot.TopLevelItems };
    }

    public async Task<ModuleAccess?> GetModuleAccessAsync(
        ClaimsPrincipal user,
        string? moduleSlug,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(moduleSlug)) return null;

        var roleCode = user.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        var snapshot = await GetSnapshotAsync(user, roleCode, cancellationToken);

        return snapshot is not null && snapshot.Access.TryGetValue(moduleSlug, out var access)
            ? access
            : null;
    }

    public async Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        var roleCode = user.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        return (await GetSnapshotAsync(user, roleCode, cancellationToken))?.AccessById;
    }

    /* ----------------------------------------------------------------------- */

    private sealed record NavigationSnapshot(
        IReadOnlyList<DashboardNavItem> TopLevelItems,
        IReadOnlyList<DashboardNavGroup> Groups,
        IReadOnlyDictionary<string, ModuleAccess> Access,
        /// <summary>
        /// False only when the user's groups hold no permission rows whatsoever,
        /// which means the data was never migrated. True as soon as a single row
        /// exists, even if nothing is granted - that is a deliberate revoke and must
        /// be honoured rather than papered over with the built-in menu.
        /// </summary>
        bool HasAnyGrant,
        /// <summary>Every module with a view grant, keyed by id (see GetEffectiveAccessByModuleIdAsync).</summary>
        IReadOnlyDictionary<long, ModuleAccess> AccessById);

    private Task<NavigationSnapshot?> GetSnapshotAsync(
        ClaimsPrincipal user, string roleCode, CancellationToken cancellationToken) =>
        RequestPermissionSnapshot.GetAsync(httpContextAccessor?.HttpContext,
            RequestPermissionSnapshot.Key(user, cacheSignal.Version, db.CompanyAuthorizationEnabled),
            () => LoadSnapshotAsync(user, roleCode, cancellationToken), cancellationToken);

    private async Task<NavigationSnapshot?> LoadSnapshotAsync(
        ClaimsPrincipal user,
        string roleCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var companyId = user.GetCompanyId();
            if (!companyId.HasValue) return null;

            var membership = await ResolveMembershipAsync(user, roleCode, cancellationToken);
            var roleIds = membership.RoleIds;
            var isSystemAccount = membership.IsSystemAccount;

            // The database membership is authoritative for every account type. An old
            // cookie may still name an ordinary or system role after its membership was
            // removed; render no protected navigation until the user signs in again.
            var platformRoleIds = db.CompanyAuthorizationEnabled
                ? await ResolvePlatformRolesAsync(user, companyId.Value, cancellationToken) : roleIds;
            if (roleIds.Count == 0 && platformRoleIds.Count == 0 && !db.CompanyAuthorizationEnabled)
                return new NavigationSnapshot([], [], new Dictionary<string, ModuleAccess>(), true,
                    new Dictionary<long, ModuleAccess>());

            // Bypass roles still read their saved capability flags. The bypass only
            // guarantees visibility so a platform administrator cannot lose the
            // navigation needed to repair permissions; it must not silently turn
            // View into Create/Edit/Delete access on business pages. System accounts
            // do not need it: they receive every supported right below.
            // A system-account code in the role claim never earns the bypass either: a
            // real member is already a system account, so reaching here with such a
            // claim means the membership was revoked or has expired.
            var bypass = !db.CompanyAuthorizationEnabled && !isSystemAccount && !IsSystemRoleCode(roleCode) && _options.BypassRoleCodes
                .Any(x => string.Equals(x, roleCode, StringComparison.OrdinalIgnoreCase));
            var hasEmployeeProfile = long.TryParse(
                user.FindFirstValue("employee_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

            // The version stamp means an Access Right Setup save invalidates every
            // cached menu at once, so changes are visible on the next page load.
            // Directory access requires explicit grants even for system accounts, so include
            // their group ids too. One administrator's directory grant must never reach another.
            var workspaceKey = $"company:{companyId}:platform:{string.Join(',', platformRoleIds)}";
            var profileKey = hasEmployeeProfile ? "employee" : "account";
            var cacheKey = isSystemAccount
                ? $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:system-account:roles:" + string.Join(',', roleIds)
                : bypass
                    ? $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:bypass:" + string.Join(',', roleIds)
                    : $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:roles:" + string.Join(',', roleIds);

            if (_options.CacheSeconds > 0 && cache.TryGetValue(cacheKey, out NavigationSnapshot? cached) && cached is not null)
            {
                return cached;
            }

            var snapshot = await BuildSnapshotAsync(
                roleIds, bypass, isSystemAccount, companyId.Value, hasEmployeeProfile, cancellationToken, platformRoleIds);

            if (_options.CacheSeconds > 0)
            {
                cache.Set(cacheKey, snapshot, TimeSpan.FromSeconds(_options.CacheSeconds));
            }

            return snapshot;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never let a navigation query take the whole page down - the caller
            // falls back to the built-in menu.
            logger.LogError(ex, "Failed to resolve database-driven navigation for role {RoleCode}.", roleCode);
            return null;
        }
    }

    private sealed record Membership(List<long> RoleIds, bool IsSystemAccount);

    private async Task<List<long>> ResolvePlatformRolesAsync(ClaimsPrincipal user, long companyId, CancellationToken ct)
    {
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return [];
        var today = companyTime == null ? DateOnly.FromDateTime(DateTime.UtcNow)
            : await companyTime.GetTodayForCompanyAsync(null, ct);
        return await db.PlatformUserRoles.AsNoTracking().Where(x => x.UserId == id && x.User.IsActive
            && x.User.DeletedAt == null && x.User.LockedAt == null && x.Role.IsActive && x.Role.DeletedAt == null
            && x.ValidFrom <= today && (x.ValidUntil == null || x.ValidUntil >= today))
            .Select(x => x.RoleId).Distinct().OrderBy(x => x).ToListAsync(ct);
    }

    /// <summary>
    /// Every group the user currently belongs to, so their menu is the union of all
    /// of them rather than just their primary group. The cookie's display-role claim
    /// is never used as a membership fallback.
    /// The user is a system account only when one of their currently valid membership
    /// rows is a configured system-account group. Membership rows are authoritative:
    /// an expired or revoked membership must take effect immediately even while the
    /// authentication cookie still contains an older display-role claim.
    /// </summary>
    private async Task<Membership> ResolveMembershipAsync(
        ClaimsPrincipal user,
        string roleCode,
        CancellationToken cancellationToken)
    {
        if (long.TryParse(
                user.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            var today = companyTime is null
                ? DateOnly.FromDateTime(DateTime.UtcNow)
                : await companyTime.GetTodayForCompanyAsync(user.GetCompanyId(), cancellationToken);
            var assignments = db.UserRoles.AsQueryable();
            if (db.CompanyAuthorizationEnabled)
            {
                var companyId = user.GetCompanyId();
                var eligible = db.EligibleCompanyUsers(companyId).Select(u => u.Id);
                assignments = db.UserRoles.IgnoreQueryFilters().Where(r => r.CompanyId == companyId && eligible.Contains(r.UserId)
                    && r.User.IsActive && r.User.DeletedAt == null && r.User.LockedAt == null);
            }
            var rows = await assignments
                .AsNoTracking()
                .Where(x => x.UserId == userId
                    && x.ValidFrom <= today
                    && (x.ValidUntil == null || x.ValidUntil >= today)
                    && x.Role.IsActive
                    && x.Role.DeletedAt == null)
                .Select(x => new { x.RoleId, x.Role.RoleCode })
                .Distinct()
                .ToListAsync(cancellationToken);

            if (rows.Count > 0)
            {
                var ids = rows.Select(x => x.RoleId).Distinct().ToList();
                ids.Sort();
                return new Membership(ids, rows.Any(x => IsSystemRoleCode(x.RoleCode)));
            }
        }

        return new Membership([], false);
    }

    private sealed record ModuleRow(
        long Id,
        string ModuleCode,
        string ModuleName,
        long? ParentModuleId,
        string ModuleType,
        string? RouteSlug,
        string? IconKey,
        int SortOrder,
        string WorkspaceScope,
        string DataScope,
        bool SupportsCreate,
        bool SupportsEdit,
        bool SupportsDelete,
        bool SupportsApprove,
        bool SupportsExport,
        bool IsSensitive);

    private sealed class Rights
    {
        public bool Create, Edit, Delete, Approve, Export, Sensitive;
        public bool SystemAccount, SavedCreate;

        public static Rights Full() => new()
        {
            Create = true, Edit = true, Delete = true, Approve = true, Export = true, Sensitive = true,
            SystemAccount = true
        };
    }

    private async Task<NavigationSnapshot> BuildSnapshotAsync(
        List<long> roleIds,
        bool bypass,
        bool isSystemAccount,
        long companyId,
        bool hasEmployeeProfile,
        CancellationToken cancellationToken, List<long>? platformRoleIds = null)
    {
        var modules = await db.Modules
            .AsNoTracking()
            .Where(x => x.IsActive && x.DeletedAt == null)
            .Select(x => new ModuleRow(
                x.Id, x.ModuleCode, x.ModuleName, x.ParentModuleId, x.ModuleType, x.RouteSlug, x.IconKey, x.SortOrder,
                x.WorkspaceScope, x.DataScope,
                x.SupportsCreate, x.SupportsEdit, x.SupportsDelete, x.SupportsApprove, x.SupportsExport, x.IsSensitive))
            .ToListAsync(cancellationToken);
        if (!db.CompanyAuthorizationEnabled) modules.RemoveAll(m=>m.ModuleCode is "EMAIL_TEMPLATES_COMPANY" or "COMPENSATION_REVIEWS");
        if (!hasEmployeeProfile)
        {
            // A technical or administrative account can operate without a fake
            // employee record. SELF and TEAM pages have no valid target for such an account,
            // so keep them out of both the sidebar and direct module lookup.
            modules.RemoveAll(module => module.DataScope is "SELF" or "TEAM");
        }
        // An otherwise active child cannot bypass a disabled or archived ancestor.
        // Repeated pruning removes the entire branch, including effective access
        // by module id used by backend grants and direct page checks.
        while (true)
        {
            var availableIds = modules.Select(m => m.Id).ToHashSet();
            if (modules.RemoveAll(m => m.ParentModuleId is { } parentId && !availableIds.Contains(parentId)) == 0) break;
        }
        var systemModuleIds = modules.Where(module => module.WorkspaceScope == "SYSTEM").Select(module => module.Id).ToArray();
        var companyModuleIds = modules.Where(module => module.WorkspaceScope == "COMPANY").Select(module => module.Id).ToArray();

        // Union the grants: any group that allows something allows it.
        var rights = new Dictionary<long, Rights>();
        // Clearing every box on a group DELETES its rows, so "this group has no
        // rows" cannot be used to detect an unmigrated database. The honest test
        // is whether the permission table holds anything at all.
        // A system-account snapshot is derived from the module table alone, so it is
        // always authoritative (never replaced by the built-in fallback menu).
        var configured = isSystemAccount || modules.Any(m => m.ModuleCode == CompanyBrowseAccess.MineCode) || await db.RoleModulePermissions
            .AnyAsync(permission => permission.CompanyId == null || permission.CompanyId == companyId, cancellationToken);

        if (isSystemAccount)
        {
            // System accounts see every active module and hold every right it
            // supports. BuildAccess still ANDs these with the module's supports_*
            // and is_sensitive flags, so nothing beyond the module definition is
            // granted. Some workflows also require a saved grant.
            foreach (var module in modules.Where(m => m.ModuleCode != CompanyBrowseAccess.DirectoryCode))
                rights[module.Id] = Rights.Full();
        }
        platformRoleIds ??= roleIds;
        if (roleIds.Count > 0 || platformRoleIds.Count > 0)
        {
            var explicitGrantModuleIds = modules.Where(m => m.ModuleCode == CompanyBrowseAccess.DirectoryCode ||
                m.RouteSlug == AddEmployeeAccessService.ModuleSlug).Select(m => m.Id).ToArray();
            var grants = await db.RoleModulePermissions
                .AsNoTracking()
                .Where(x => x.CanView
                    && (!isSystemAccount || explicitGrantModuleIds.Contains(x.ModuleId))
                    && ((x.CompanyId == null && systemModuleIds.Contains(x.ModuleId) && platformRoleIds.Contains(x.RoleId))
                        || (x.CompanyId == companyId && companyModuleIds.Contains(x.ModuleId) && roleIds.Contains(x.RoleId))))
                .Select(x => new
                {
                    x.ModuleId, x.CanCreate, x.CanEdit, x.CanDelete, x.CanApprove, x.CanExport, x.CanViewSensitive
                })
                .ToListAsync(cancellationToken);

            foreach (var grant in grants)
            {
                if (!rights.TryGetValue(grant.ModuleId, out var merged))
                {
                    merged = new Rights();
                    rights[grant.ModuleId] = merged;
                }

                merged.SavedCreate |= grant.CanCreate;
                merged.Create |= grant.CanCreate;
                merged.Edit |= grant.CanEdit;
                merged.Delete |= grant.CanDelete;
                merged.Approve |= grant.CanApprove;
                merged.Export |= grant.CanExport;
                merged.Sensitive |= grant.CanViewSensitive;
            }
        }

        if (bypass)
        {
            // Visibility-only safety net. Saved permission rows still decide every
            // action capability, so HR pages remain read-only unless explicitly
            // granted Create/Edit/etc.
            foreach (var module in modules.Where(m => m.ModuleCode != CompanyBrowseAccess.DirectoryCode))
                rights.TryAdd(module.Id, new Rights());
        }

        // Like the company chooser, this read-only self-service page reveals only the caller's
        // existing assignments. It is not an administrator grant and cannot confer membership.
        foreach (var module in modules.Where(m => m.ModuleCode == CompanyBrowseAccess.MineCode))
            rights.TryAdd(module.Id, new Rights());

        var allowedActionsByModule = new Dictionary<long, HashSet<string>>();
        if (isSystemAccount)
        {
            var allActions = await db.ModuleActions
                .AsNoTracking()
                .Where(a => a.IsActive && a.DeletedAt == null && a.ActionCode != "parameters.default-password")
                .Select(a => new { a.ModuleId, a.ActionCode })
                .ToListAsync(cancellationToken);
            foreach (var a in allActions)
            {
                if (!allowedActionsByModule.TryGetValue(a.ModuleId, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    allowedActionsByModule[a.ModuleId] = set;
                }
                set.Add(a.ActionCode);
            }
        }
        else if (roleIds.Count > 0 || platformRoleIds.Count > 0)
        {
            var actionGrants = await (
                from p in db.RoleModuleActionPermissions.AsNoTracking()
                join a in db.ModuleActions.AsNoTracking() on p.ModuleActionId equals a.Id
                where p.IsAllowed
                   && a.IsActive && a.DeletedAt == null
                   && a.ActionCode != "parameters.default-password"
                   && (db.CompanyAuthorizationEnabled
                       ? ((p.CompanyId == null && platformRoleIds.Contains(p.RoleId) && systemModuleIds.Contains(a.ModuleId))
                           || (p.CompanyId == companyId && roleIds.Contains(p.RoleId) && companyModuleIds.Contains(a.ModuleId)))
                       : roleIds.Contains(p.RoleId) && (p.CompanyId == null || p.CompanyId == companyId))
                select new { a.ModuleId, a.ActionCode }
            ).ToListAsync(cancellationToken);

            foreach (var g in actionGrants)
            {
                if (!allowedActionsByModule.TryGetValue(g.ModuleId, out var set))
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    allowedActionsByModule[g.ModuleId] = set;
                }
                set.Add(g.ActionCode);
            }
        }

        var appraisalRoot = modules.FirstOrDefault(module =>
            module.ModuleCode == "APPRAISAL" && module.ModuleType == "GROUP" && module.ParentModuleId == null);
        var assignedQueue = modules.FirstOrDefault(module => module.RouteSlug == AppraisalAuthorization.AssignedAppraisalRoutes[0]);
        var queueParentId = appraisalRoot?.Id;
        if (appraisalRoot != null && assignedQueue?.ParentModuleId is { } configuredParentId)
        {
            var parents = modules.ToDictionary(module => module.Id, module => module.ParentModuleId);
            var visited = new HashSet<long>();
            for (long? id = configuredParentId; id is { } parentId && visited.Add(parentId); id = parents.GetValueOrDefault(parentId))
            {
                if (parentId != appraisalRoot.Id) continue;
                queueParentId = configuredParentId;
                break;
            }
        }

        // Use the configured queue slot for every authorized route into the shared page.
        var childrenOf = modules
            .Select(module => queueParentId.HasValue && module.RouteSlug is { } slug && AppraisalAuthorization.IsAssignedQueue(slug)
                ? module with { ParentModuleId = queueParentId, SortOrder = assignedQueue?.SortOrder ?? module.SortOrder }
                : module)
            .Where(x => x.ParentModuleId.HasValue)
            .GroupBy(x => x.ParentModuleId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(x => x.SortOrder)
                    .ThenBy(x => x.RouteSlug is { } slug && AppraisalAuthorization.IsAssignedQueue(slug) ? assignedQueue?.Id ?? x.Id : x.Id)
                    .ToList());

        var access = new Dictionary<string, ModuleAccess>(StringComparer.OrdinalIgnoreCase);
        var topLevelItems = new List<DashboardNavItem>();
        var groups = new List<DashboardNavGroup>();

        var topLevel = modules
            .Where(x => x.ParentModuleId is null && x.ModuleType == "GROUP")
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Id);

        foreach (var group in topLevel)
        {
            var items = new List<DashboardNavItem>();
            Flatten(group, items, group.ModuleName, childrenOf, rights, access, allowedActionsByModule, depth: 0);

            // Appraisal task modules remain separate authorization boundaries inside workspace tabs.
            foreach (var (workspaceSlug, taskSlug, title) in new[]
            {
                ("my-appraisal", "self-assessment", "My Appraisal")
            })
            {
                var taskIndex = items.FindIndex(item => !item.IsSection && item.Slug == taskSlug);
                if (taskIndex < 0) continue;
                if (items.Any(item => !item.IsSection && item.Slug == workspaceSlug)) items.RemoveAt(taskIndex);
                else items[taskIndex] = items[taskIndex] with { Title = title };
            }

            foreach (var (scorecard, workspace, title) in new[]
            {
                ("my-scorecard", "my-appraisal", "My Appraisal")
            })
            {
                var index = items.FindIndex(item => item.Slug == scorecard);
                if (index < 0) continue;
                if (access.TryGetValue(workspace, out var main) &&
                    AppraisalAuthorization.CoversReviewAccess(main, access[scorecard]))
                    items.RemoveAt(index);
                else if (!access.ContainsKey(workspace) &&
                    !items.Any(item => AppraisalAuthorization.ReviewWorkspace(item.Slug) == workspace && item.Slug != scorecard))
                    items[index] = items[index] with { Title = title };
            }
            var reviewerEntry = AppraisalAuthorization.AssignedAppraisalRoutes
                .Concat(AppraisalAuthorization.AssignedFeedbackRoutes).FirstOrDefault(slug => items.Any(item => item.Slug == slug));
            if (reviewerEntry != null)
            {
                // The accessible variants remain available through the queue's tabs.
                items.RemoveAll(item => AppraisalAuthorization.IsAssignedQueue(item.Slug) && item.Slug != reviewerEntry);
                var reviewerIndex = items.FindIndex(item => item.Slug == reviewerEntry);
                items[reviewerIndex] = items[reviewerIndex] with { Title = assignedQueue?.ModuleName ?? "Assigned to Me" };
            }

            // Groups are containers only. Do not manufacture an Overview page for
            // them; an empty group stays out of navigation until it has a visible page.
            if (!items.Any(x => !x.IsSection)) continue;

            groups.Add(new DashboardNavGroup(
                group.ModuleName,
                DashboardIconCatalog.ForModule(group.ModuleCode, group.IconKey),
                items) { ModuleCode = group.ModuleCode });
        }

        var routeOwners = await db.Modules.AsNoTracking().Where(m => m.RouteSlug != null || m.ModuleCode == "CALCULATION_GUIDE")
            .Select(m => new { m.Id, m.RouteSlug, m.ModuleCode, m.DeletedAt }).ToListAsync(cancellationToken);
        // Keep the old guide link available until the module migration is installed.
        if (!routeOwners.Any(module => module.ModuleCode == "CALCULATION_GUIDE" ||
                string.Equals(module.RouteSlug, "calculation-guide", StringComparison.OrdinalIgnoreCase)) &&
            modules.Any(module => module.ModuleCode == "APPRAISAL") &&
            groups.SelectMany(group => group.Items).Any(item =>
                AppraisalAuthorization.Slugs.Contains(item.Slug) || item.Slug == "appraisal-360"))
        {
            var guide = new DashboardNavItem("Calculation Guide", "calculation-guide");
            var appraisalIndex = groups.FindIndex(group => group.ModuleCode == "APPRAISAL");
            if (appraisalIndex >= 0)
            {
                var appraisal = groups[appraisalIndex];
                groups[appraisalIndex] = appraisal with { Items = [guide, .. appraisal.Items] };
            }
            else
            {
                var appraisal = modules.Single(module => module.ModuleCode == "APPRAISAL");
                groups.Add(new DashboardNavGroup(appraisal.ModuleName,
                    DashboardIconCatalog.ForModule(appraisal.ModuleCode, appraisal.IconKey), [guide])
                    { ModuleCode = appraisal.ModuleCode });
            }
        }

        // Dashboard is rendered by the layout itself. Every other permitted,
        // top-level PAGE becomes a direct sidebar link in the same order shown by
        // Module Setup and Access Right Setup.
        foreach (var page in modules
                     .Where(x => x.ParentModuleId is null && x.ModuleType == "PAGE"
                         && x.RouteSlug is not null && rights.ContainsKey(x.Id))
                     .OrderBy(x => x.SortOrder)
                     .ThenBy(x => x.Id))
        {
            var routeSlug = page.RouteSlug!;
            var pageAccess = BuildAccess(page, rights[page.Id], "Workspace", allowedActionsByModule.GetValueOrDefault(page.Id));
            access.TryAdd(routeSlug, pageAccess);
            if (!page.ModuleCode.Equals("COMPANY", StringComparison.OrdinalIgnoreCase)
                && !page.ModuleCode.Equals("DASHBOARD", StringComparison.OrdinalIgnoreCase)
                && !routeSlug.Equals("dashboard", StringComparison.OrdinalIgnoreCase)
                && CanOpenMenuPage(pageAccess))
            {
                topLevelItems.Add(new DashboardNavItem(
                    page.ModuleName,
                    routeSlug,
                    AccessNote(page, rights[page.Id])));
            }
        }

        // Ensure all permitted modules with a route slug (including sub-page and setup modules)
        // are accessible via GetModuleAccessAsync.
        foreach (var m in modules.Where(m => rights.ContainsKey(m.Id)))
        {
            var builtAccess = BuildAccess(m, rights[m.Id], string.Empty, allowedActionsByModule.GetValueOrDefault(m.Id));
            if (!string.IsNullOrWhiteSpace(m.RouteSlug))
            {
                access.TryAdd(m.RouteSlug!, builtAccess);
            }
            if (!string.IsNullOrWhiteSpace(m.ModuleCode))
            {
                access.TryAdd(m.ModuleCode, builtAccess);
                var alias = m.ModuleCode.ToLowerInvariant().Replace('_', '-');
                // A legacy code alias must never impersonate another module's real route,
                // including an inactive route. In particular global setup cannot authorize company setup.
                if (!routeOwners.Any(owner => owner.DeletedAt == null && owner.Id != m.Id && string.Equals(owner.RouteSlug, alias, StringComparison.OrdinalIgnoreCase)))
                    access.TryAdd(alias, builtAccess);
            }
        }

        // The legacy approvals link uses one of the real approval inboxes.
        if (!access.ContainsKey("claim-approval") && !access.ContainsKey("leave-approval"))
        {
            topLevelItems.RemoveAll(item => item.Slug == "my-approvals");
            groups = groups.Select(group => group with
                { Items = group.Items.Where(item => item.Slug != "my-approvals").ToList() })
                .Where(group => group.Items.Any(item => !item.IsSection))
                .ToList();
        }

        // Same rights, keyed by module id, for modules the slug dictionary cannot hold
        // (GROUP rows and pages without a route slug). Built from the same `rights`
        // union, so it never grants more than the sidebar/route guard computation.
        var accessById = modules
            .Where(module => rights.ContainsKey(module.Id))
            .ToDictionary(module => module.Id, module => BuildAccess(module, rights[module.Id], string.Empty, allowedActionsByModule.GetValueOrDefault(module.Id)));

        return new NavigationSnapshot(topLevelItems, groups, access, configured, accessById);
    }

    /// <summary>
    /// Walks a branch into the flat "links, then section headings" shape the sidebar
    /// renders. Direct pages are emitted before any section because the sidebar is a
    /// flat two-level list: a page placed after a heading would look like it belongs
    /// under that heading. Within each of the two passes sort order is preserved.
    /// </summary>
    private static void Flatten(
        ModuleRow parent,
        List<DashboardNavItem> items,
        string groupTitle,
        Dictionary<long, List<ModuleRow>> childrenOf,
        Dictionary<long, Rights> rights,
        Dictionary<string, ModuleAccess> access,
        Dictionary<long, HashSet<string>> allowedActionsByModule,
        int depth)
    {
        if (depth > 6) return; // cycle guard; the real tree is at most 4 deep
        if (!childrenOf.TryGetValue(parent.Id, out var children)) return;

        IEnumerable<ModuleRow> orderedChildren = parent.ModuleCode == "ASSET_MANAGEMENT"
            ? children
            : children.OrderBy(child => child.ModuleType == "GROUP");
        foreach (var child in orderedChildren)
        {
            if (child.ModuleType != "GROUP")
            {
                if (!rights.TryGetValue(child.Id, out var childRights) || string.IsNullOrWhiteSpace(child.RouteSlug)) continue;

                // Company master remains an authorization boundary and editor destination,
                // but My Companies owns its user-facing Add/Edit entry points.
                var childAccess = BuildAccess(child, childRights, groupTitle, allowedActionsByModule.GetValueOrDefault(child.Id));
                if (!child.ModuleCode.Equals("COMPANY", StringComparison.OrdinalIgnoreCase) && CanOpenMenuPage(childAccess))
                    items.Add(new DashboardNavItem(child.ModuleName, child.RouteSlug, AccessNote(child, childRights)));
                access.TryAdd(child.RouteSlug, childAccess);
                continue;
            }

            var nested = new List<DashboardNavItem>();
            Flatten(child, nested, groupTitle, childrenOf, rights, access, allowedActionsByModule, depth + 1);
            if (!nested.Any(x => !x.IsSection)) continue;

            // My Profile already presents these SELF pages as tabs. Keep every
            // child in the access dictionary for backend/tab authorization, but
            // represent the whole branch with one sidebar link instead of
            // repeating all eight tabs in navigation.
            if (child.ModuleCode.Equals("SELF_SERVICE", StringComparison.OrdinalIgnoreCase))
            {
                var firstAllowedTab = nested.First(x => !x.IsSection);
                if (!items.Any(item => item.Slug.Equals("my-profile", StringComparison.OrdinalIgnoreCase)))
                {
                    items.Add(new DashboardNavItem("My Profile", firstAllowedTab.Slug, "View"));
                }
                continue;
            }

            var sectionKey = child.ModuleCode is "LEAVE_SETTINGS" or "PAYSLIP_SETTINGS" ? child.ModuleCode : string.Empty;
            items.Add(new DashboardNavItem(child.ModuleName, sectionKey, string.Empty, true));
            items.AddRange(nested);
        }
    }

    private static bool CanOpenMenuPage(ModuleAccess access) =>
        !RetiredModuleSlugs.IsTeamProfile(access.RouteSlug) &&
        !access.RouteSlug.Equals(RetiredModuleSlugs.MyTaxReliefs, StringComparison.OrdinalIgnoreCase) &&
        !access.ModuleCode.Equals("ADD_EMPLOYEE", StringComparison.OrdinalIgnoreCase) &&
        !access.RouteSlug.Equals("add-employee", StringComparison.OrdinalIgnoreCase) &&
        (access.RouteSlug != "appraisal-360" || access.CanViewSensitive && access.DataScope == "COMPANY");

    private static ModuleAccess BuildAccess(
        ModuleRow module,
        Rights rights,
        string groupTitle,
        IReadOnlySet<string>? allowedActions = null) =>
        new(module.Id,
            module.ModuleCode,
            module.ModuleName,
            module.RouteSlug ?? string.Empty,
            groupTitle,
            rights.Create && module.SupportsCreate,
            rights.Edit && module.SupportsEdit,
            rights.Delete && module.SupportsDelete,
            rights.Approve && module.SupportsApprove,
            rights.Export && module.SupportsExport,
            rights.Sensitive && module.IsSensitive,
            module.DataScope,
            rights.SystemAccount)
        {
            HasSavedCreate = rights.SavedCreate,
            AllowedActions = allowedActions ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        };

    /// <summary>
    /// The small grey label under each sidebar link. The hard-coded catalog used
    /// hand-written scope notes; here it is derived from the granted rights so it
    /// always tells the truth about what the user can do.
    /// </summary>
    private static string AccessNote(ModuleRow module, Rights rights)
    {
        var canCreate = rights.Create && module.SupportsCreate;
        var canEdit = rights.Edit && module.SupportsEdit;
        var canDelete = rights.Delete && module.SupportsDelete;
        var canApprove = rights.Approve && module.SupportsApprove;
        var canExport = rights.Export && module.SupportsExport;

        var everythingSupported =
            canCreate == module.SupportsCreate &&
            canEdit == module.SupportsEdit &&
            canDelete == module.SupportsDelete &&
            canApprove == module.SupportsApprove &&
            canExport == module.SupportsExport;

        var hasWrite = canCreate || canEdit || canDelete || canApprove;

        if (hasWrite) return everythingSupported ? "Full" : "Manage";
        return canExport ? "View / Export" : "View";
    }
}
