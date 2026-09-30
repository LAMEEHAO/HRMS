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
/// group they belong to.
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
    bool CanViewSensitive);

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
}

public sealed class NavigationPermissionService(
    HrmsDbContext db,
    IRoleDashboardCatalog catalog,
    IMemoryCache cache,
    INavigationCacheSignal cacheSignal,
    IOptions<NavigationOptions> navigationOptions,
    ILogger<NavigationPermissionService> logger) : INavigationPermissionService
{
    private readonly NavigationOptions _options = navigationOptions.Value;

    public bool IsDatabaseDriven => _options.DatabaseDriven;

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
        if (snapshot.Groups.Count == 0)
        {
            logger.LogInformation(
                "Role {RoleCode} has permission rows but no viewable page; rendering an empty sidebar.",
                roleCode);
        }

        return fallback with { Groups = snapshot.Groups };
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

    /* ----------------------------------------------------------------------- */

    private sealed record NavigationSnapshot(
        IReadOnlyList<DashboardNavGroup> Groups,
        IReadOnlyDictionary<string, ModuleAccess> Access,
        /// <summary>
        /// False only when the user's groups hold no permission rows whatsoever,
        /// which means the data was never migrated. True as soon as a single row
        /// exists, even if nothing is granted - that is a deliberate revoke and must
        /// be honoured rather than papered over with the built-in menu.
        /// </summary>
        bool HasAnyGrant);

    private async Task<NavigationSnapshot?> GetSnapshotAsync(
        ClaimsPrincipal user,
        string roleCode,
        CancellationToken cancellationToken)
    {
        try
        {
            var bypass = _options.BypassRoleCodes
                .Any(x => string.Equals(x, roleCode, StringComparison.OrdinalIgnoreCase));
            var companyId = user.GetCompanyId();
            if (!companyId.HasValue) return null;

            // Bypass roles still read their saved capability flags. The bypass only
            // guarantees visibility so a platform administrator cannot lose the
            // navigation needed to repair permissions; it must not silently turn
            // View into Create/Edit/Delete access on business pages.
            List<long> roleIds = await ResolveRoleIdsAsync(user, roleCode, cancellationToken);
            if (!bypass && roleIds.Count == 0) return null;
            var hasEmployeeProfile = long.TryParse(
                user.FindFirstValue("employee_id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _);

            // The version stamp means an Access Right Setup save invalidates every
            // cached menu at once, so changes are visible on the next page load.
            var workspaceKey = $"company:{companyId}";
            var profileKey = hasEmployeeProfile ? "employee" : "account";
            var cacheKey = bypass
                ? $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:bypass:" + string.Join(',', roleIds)
                : $"navigation:v{cacheSignal.Version}:{workspaceKey}:{profileKey}:roles:" + string.Join(',', roleIds);

            if (_options.CacheSeconds > 0 && cache.TryGetValue(cacheKey, out NavigationSnapshot? cached) && cached is not null)
            {
                return cached;
            }

            var snapshot = await BuildSnapshotAsync(
                roleIds, bypass, companyId.Value, hasEmployeeProfile, cancellationToken);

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

    /// <summary>
    /// Every group the user currently belongs to, so their menu is the union of all
    /// of them rather than just their primary group. Falls back to the role in the
    /// authentication cookie when the membership rows cannot be read.
    /// </summary>
    private async Task<List<long>> ResolveRoleIdsAsync(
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
            var ids = await db.UserRoles
                .AsNoTracking()
                .Where(x => x.UserId == userId
                    && x.ValidFrom <= today
                    && (x.ValidUntil == null || x.ValidUntil >= today)
                    && x.Role.IsActive
                    && x.Role.DeletedAt == null)
                .Select(x => x.RoleId)
                .Distinct()
                .ToListAsync(cancellationToken);

            if (ids.Count > 0)
            {
                ids.Sort();
                return ids;
            }
        }

        // No usable membership rows: trust the signed-in role claim so the user is
        // not locked out by a data gap.
        if (string.IsNullOrWhiteSpace(roleCode)) return [];

        return await db.Roles
            .AsNoTracking()
            .Where(x => x.RoleCode == roleCode && x.IsActive && x.DeletedAt == null)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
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
    }

    private async Task<NavigationSnapshot> BuildSnapshotAsync(
        List<long> roleIds,
        bool bypass,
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
        var configured = await db.RoleModulePermissions
            .AnyAsync(permission => permission.CompanyId == null || permission.CompanyId == companyId, cancellationToken);

        if (roleIds.Count > 0)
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
        var groups = new List<DashboardNavGroup>();

        var topLevel = modules
            .Where(x => x.ParentModuleId is null && x.ModuleType == "GROUP")
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Id);

        foreach (var group in topLevel)
        {
            var items = new List<DashboardNavItem>();
            Flatten(group, items, group.ModuleName, childrenOf, rights, access, depth: 0);

            // A group with nothing visible inside it would render as an empty
            // accordion, so drop it. This is what hides Onboarding, Reporting and
            // Access, which are real rows with no children.
            if (!items.Any(x => !x.IsSection)) continue;

            groups.Add(new DashboardNavGroup(
                group.ModuleName,
                string.IsNullOrWhiteSpace(group.IconKey) ? "settings" : group.IconKey,
                items));
        }

        // The standalone Dashboard page is rendered by the layout itself, but it is
        // still a real module, so expose its rights for the route guard.
        foreach (var page in modules.Where(x =>
                     x.ParentModuleId is null && x.ModuleType == "PAGE" && x.RouteSlug is not null && rights.ContainsKey(x.Id)))
        {
            access.TryAdd(page.RouteSlug!, BuildAccess(page, rights[page.Id], "Dashboard"));
        }

        return new NavigationSnapshot(groups, access, configured);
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
            rights.Sensitive && module.IsSensitive);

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
