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
    bool IsSystemAccount = false);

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
    /// The dashboard definition for the signed-in user. Role metadata (name, slug,
    /// scope label and welcome copy) comes from the built-in catalog for standard
    /// roles and a safe generic definition for custom user groups. Navigation groups
    /// are replaced from the database when the database-driven flag is on.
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
    IHttpContextAccessor? httpContextAccessor = null) : INavigationPermissionService
{
    /// <summary>HttpContext.Items key prefix for the per-request system-account result (bool), followed by the user id.</summary>
    public const string SystemAccountItemKeyPrefix = "hrms:system-account:";

    private readonly NavigationOptions _options = navigationOptions.Value;

    public bool IsDatabaseDriven => _options.DatabaseDriven;

    public IReadOnlyList<string> SystemRoleCodes => _options.EffectiveSystemAccountRoleCodes;

    public bool IsSystemRoleCode(string? roleCode) =>
        !string.IsNullOrWhiteSpace(roleCode)
        && SystemRoleCodes.Any(code => string.Equals(code, roleCode.Trim(), StringComparison.OrdinalIgnoreCase));

    public async Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
    {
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
        var fallback = catalog.FindByRoleCode(roleCode);
        var claimedRoleName = user.FindFirstValue("role_name");
        if (fallback is not null && !string.IsNullOrWhiteSpace(claimedRoleName)
            && !catalog.All.Any(definition => definition.RoleCode.Equals(roleCode, StringComparison.OrdinalIgnoreCase)))
        {
            fallback = fallback with { RoleName = claimedRoleName.Trim() };
        }

        if (!_options.DatabaseDriven || fallback is null) return fallback;

        var snapshot = await GetSnapshotAsync(user, roleCode, cancellationToken);

        // A system-account claim without a snapshot means the membership behind it is
        // gone (a real system account always gets one). Never show the built-in
        // System Developer / Super Admin menu from the claim alone.
        if (snapshot is null && IsSystemRoleCode(roleCode))
        {
            logger.LogWarning("Role claim {RoleCode} is not backed by a current membership; rendering an empty sidebar.", roleCode);
            return fallback with { Groups = [] };
        }

        // Fail open ONLY when there is no permission data to read - a failed query,
        // or a group that has never had a single row written for it. That means the
        // migration has not run, not that the user is meant to see nothing.
        if (snapshot is null || !snapshot.HasAnyGrant)
        {
            logger.LogWarning(
                "No navigation permissions found for role {RoleCode}; falling back to the built-in menu. "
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

    private async Task<NavigationSnapshot?> GetSnapshotAsync(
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

            // Bypass roles still read their saved capability flags. The bypass only
            // guarantees visibility so a platform administrator cannot lose the
            // navigation needed to repair permissions; it must not silently turn
            // View into Create/Edit/Delete access on business pages. System accounts
            // do not need it: they receive every supported right below.
            // A system-account code in the role claim never earns the bypass either: a
            // real member is already a system account, so reaching here with such a
            // claim means the membership was revoked or has expired.
            var bypass = !isSystemAccount && !IsSystemRoleCode(roleCode) && _options.BypassRoleCodes
                .Any(x => string.Equals(x, roleCode, StringComparison.OrdinalIgnoreCase));
            if (!isSystemAccount && !bypass && roleIds.Count == 0) return null;
            var hasEmployeeProfile = long.TryParse(
                user.FindFirstValue("employee_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

            // The version stamp means an Access Right Setup save invalidates every
            // cached menu at once, so changes are visible on the next page load.
            // A system-account snapshot does not depend on group ids, so it has its
            // own key and can never be served to (or from) an ordinary group union.
            var workspaceKey = $"company:{companyId}";
            var profileKey = hasEmployeeProfile ? "employee" : "account";
            var cacheKey = isSystemAccount
                ? $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:system-account"
                : bypass
                    ? $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:bypass:" + string.Join(',', roleIds)
                    : $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:roles:" + string.Join(',', roleIds);

            if (_options.CacheSeconds > 0 && cache.TryGetValue(cacheKey, out NavigationSnapshot? cached) && cached is not null)
            {
                return cached;
            }

            var snapshot = await BuildSnapshotAsync(
                roleIds, bypass, isSystemAccount, companyId.Value, hasEmployeeProfile, cancellationToken);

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

    /// <summary>
    /// Every group the user currently belongs to, so their menu is the union of all
    /// of them rather than just their primary group. Falls back to the role in the
    /// authentication cookie when the user has no usable membership rows, but only
    /// for ordinary groups.
    /// The user is a system account only when one of their currently valid membership
    /// rows is a configured system-account group. The fallback never marks the user a
    /// system account and never resolves to a system-account group id, so removing
    /// someone's last Super Admin membership takes effect without waiting for their
    /// cookie to expire.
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
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var rows = await db.UserRoles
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

        // No usable membership rows: trust the signed-in role claim so the user is
        // not locked out by a data gap. The claimed group must still be active.
        // A system-account group is never taken from the claim: "no valid rows" is
        // exactly what revoking (or expiring) someone's last Super Admin / System
        // Developer membership leaves behind, and the cookie keeps the old claim.
        if (string.IsNullOrWhiteSpace(roleCode) || IsSystemRoleCode(roleCode)) return new Membership([], false);

        var systemCodes = SystemRoleCodes.ToArray();
        var claimed = await db.Roles
            .AsNoTracking()
            .Where(x => x.RoleCode == roleCode && x.IsActive && x.DeletedAt == null
                && !systemCodes.Contains(x.RoleCode))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        return new Membership(claimed, false);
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
        public bool SystemAccount;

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
        CancellationToken cancellationToken)
    {
        var modules = await db.Modules
            .AsNoTracking()
            .Where(x => x.IsActive && x.DeletedAt == null)
            .Select(x => new ModuleRow(
                x.Id, x.ModuleCode, x.ModuleName, x.ParentModuleId, x.ModuleType, x.RouteSlug, x.IconKey, x.SortOrder,
                x.WorkspaceScope, x.DataScope,
                x.SupportsCreate, x.SupportsEdit, x.SupportsDelete, x.SupportsApprove, x.SupportsExport, x.IsSensitive))
            .ToListAsync(cancellationToken);
        if (!hasEmployeeProfile)
        {
            // A technical or administrative account can operate without a fake
            // employee record. SELF and TEAM pages have no valid target for such an account,
            // so keep them out of both the sidebar and direct module lookup.
            modules.RemoveAll(module => module.DataScope is "SELF" or "TEAM");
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
        var configured = isSystemAccount || await db.RoleModulePermissions
            .AnyAsync(permission => permission.CompanyId == null || permission.CompanyId == companyId, cancellationToken);

        if (isSystemAccount)
        {
            // System accounts see every active module and hold every right it
            // supports. BuildAccess still ANDs these with the module's supports_*
            // and is_sensitive flags, so nothing beyond the module definition is
            // granted. Saved permission rows are deliberately not read.
            foreach (var module in modules)
                rights[module.Id] = Rights.Full();
        }
        else if (roleIds.Count > 0)
        {
            var grants = await db.RoleModulePermissions
                .AsNoTracking()
                .Where(x => roleIds.Contains(x.RoleId) && x.CanView
                    && ((x.CompanyId == null && systemModuleIds.Contains(x.ModuleId))
                        || (x.CompanyId == companyId && companyModuleIds.Contains(x.ModuleId))))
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
            foreach (var module in modules)
                rights.TryAdd(module.Id, new Rights());
        }

        var childrenOf = modules
            .Where(x => x.ParentModuleId.HasValue)
            .GroupBy(x => x.ParentModuleId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).ToList());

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
            Flatten(group, items, group.ModuleName, childrenOf, rights, access, depth: 0);

            // A permitted top-level group is a usable module even before child
            // pages are added. Its synthetic overview route is resolved from the
            // group id, so administrators never need to hard-code a route in C#.
            if (rights.TryGetValue(group.Id, out var groupRights))
            {
                var overviewSlug = ModuleSetupConstants.GroupOverviewRoutePrefix
                    + group.Id.ToString(CultureInfo.InvariantCulture);
                items.Insert(0, new DashboardNavItem("Overview", overviewSlug, "View"));
                access.TryAdd(overviewSlug,
                    BuildAccess(group, groupRights, group.ModuleName) with { RouteSlug = overviewSlug });
            }

            if (!items.Any(x => !x.IsSection)) continue;

            groups.Add(new DashboardNavGroup(
                group.ModuleName,
                string.IsNullOrWhiteSpace(group.IconKey) ? "settings" : group.IconKey,
                items));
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
            var pageAccess = BuildAccess(page, rights[page.Id], "Workspace");
            access.TryAdd(routeSlug, pageAccess);
            if (!page.ModuleCode.Equals("DASHBOARD", StringComparison.OrdinalIgnoreCase)
                && !routeSlug.Equals("dashboard", StringComparison.OrdinalIgnoreCase))
            {
                topLevelItems.Add(new DashboardNavItem(
                    page.ModuleName,
                    routeSlug,
                    AccessNote(page, rights[page.Id])));
            }
        }

        // Same rights, keyed by module id, for modules the slug dictionary cannot hold
        // (GROUP rows and pages without a route slug). Built from the same `rights`
        // union, so it never grants more than the sidebar/route guard computation.
        var accessById = modules
            .Where(module => rights.ContainsKey(module.Id))
            .ToDictionary(module => module.Id, module => BuildAccess(module, rights[module.Id], string.Empty));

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
        int depth)
    {
        if (depth > 6) return; // cycle guard; the real tree is at most 4 deep
        if (!childrenOf.TryGetValue(parent.Id, out var children)) return;

        foreach (var child in children)
        {
            if (child.ModuleType == "GROUP") continue;
            if (!rights.TryGetValue(child.Id, out var childRights)) continue;
            if (string.IsNullOrWhiteSpace(child.RouteSlug)) continue;

            items.Add(new DashboardNavItem(child.ModuleName, child.RouteSlug, AccessNote(child, childRights)));
            access.TryAdd(child.RouteSlug, BuildAccess(child, childRights, groupTitle));
        }

        foreach (var child in children)
        {
            if (child.ModuleType != "GROUP") continue;
            var nested = new List<DashboardNavItem>();
            Flatten(child, nested, groupTitle, childrenOf, rights, access, depth + 1);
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

            items.Add(new DashboardNavItem(child.ModuleName, string.Empty, string.Empty, true));
            items.AddRange(nested);
        }
    }

    private static ModuleAccess BuildAccess(ModuleRow module, Rights rights, string groupTitle) =>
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
            rights.SystemAccount);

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
