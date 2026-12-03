using System.Security.Claims;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class AccessRightSetupModel(
    IAccessRightSetupService accessRightService,
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver,
    HrmsLogin.Data.HrmsDbContext? db = null,
    INavigationCacheSignal? navigationCache = null) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;

    public IReadOnlyList<UserGroupListItem> Groups { get; private set; } = [];
    public AccessRightMatrix? Matrix { get; private set; }
    public bool CanEdit { get; private set; }
    [BindProperty(SupportsGet = true)] public string EditorScope { get; set; } = "company";
    public string ScopeLabel => db?.CompanyAuthorizationEnabled == true
        ? EditorScope == "platform" ? Loc.T("Platform permissions") : Loc.T("Current company permissions") : Loc.T("Access Right Setup");
    public string CurrentModuleSlug => db?.CompanyAuthorizationEnabled == true && EditorScope == "platform"
        ? "platform-access-rights" : "access-right-setup";
    public string PageTitle => db?.CompanyAuthorizationEnabled == true
        ? EditorScope == "platform" ? Loc.T("Platform Access Rights") : Loc.T("Company Access Right Setup") : Loc.T("Access Right Setup");

    [BindProperty(SupportsGet = true)]
    public long? GroupId { get; set; }

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    // ------------------------------------------------------------------ GET

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        // Keep old bookmarks working, but never display platform permissions at
        // the company editor's URL or highlight the company sidebar item.
        if (CurrentModuleSlug == "platform-access-rights"
            && !string.Equals(RouteData.Values["permissionEditor"]?.ToString(), CurrentModuleSlug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/AccessRightSetup", new { roleDashboard, permissionEditor = CurrentModuleSlug, groupId = GroupId });

        if (db is not null && (!db.CompanyAuthorizationEnabled || CurrentModuleSlug == "platform-access-rights"))
        {
            await SystemThemeAccess.EnsureActionSeededAsync(db, navigationCache, cancellationToken);
        }

        await LoadAsync(cancellationToken);
        return Page();
    }

    // ----------------------------------------------------------------- POST

    /// <summary>
    /// Checkboxes only post when ticked, so each permission column arrives as a
    /// list of module ids. Anything absent means "not granted", which is exactly
    /// how the service interprets a missing row.
    /// </summary>
    public async Task<IActionResult> OnPostSaveAsync(
        string roleDashboard,
        long groupId,
        long[]? viewIds,
        long[]? createIds,
        long[]? editIds,
        long[]? deleteIds,
        long[]? approveIds,
        long[]? exportIds,
        long[]? sensitiveIds,
        long[]? presentIds,
        long[]? actionIds,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var view = (viewIds ?? []).ToHashSet();
        var create = (createIds ?? []).ToHashSet();
        var edit = (editIds ?? []).ToHashSet();
        var del = (deleteIds ?? []).ToHashSet();
        var approve = (approveIds ?? []).ToHashSet();
        var export = (exportIds ?? []).ToHashSet();
        var sensitive = (sensitiveIds ?? []).ToHashSet();
        var allowedActionList = (actionIds ?? []).ToList();

        // presentIds lists every module rendered on the page, so modules the user
        // cleared are still considered (and their rows removed).
        var present = (presentIds ?? []).ToHashSet();
        foreach (var id in view.Concat(create).Concat(edit).Concat(del)
            .Concat(approve).Concat(export).Concat(sensitive))
        {
            present.Add(id);
        }

        var rows = present
            .Select(id => new AccessRightPostedRow
            {
                ModuleId = id,
                CanView = view.Contains(id),
                CanCreate = create.Contains(id),
                CanEdit = edit.Contains(id),
                CanDelete = del.Contains(id),
                CanApprove = approve.Contains(id),
                CanExport = export.Contains(id),
                CanViewSensitive = sensitive.Contains(id),
                AllowedActionIds = allowedActionList
            })
            .ToList();

        var result = await accessRightService.SaveAsync(
            groupId, rows, GetUserId(), CanEdit, cancellationToken);

        if (result.Succeeded) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;

        return RedirectToPage("/Dashboard/AccessRightSetup", new { roleDashboard, groupId, permissionEditor = CurrentModuleSlug });
    }

    public async Task<IActionResult> OnPostCopyFromAsync(
        string roleDashboard, long groupId, long sourceGroupId, CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var result = await accessRightService.CopyFromAsync(
            groupId, sourceGroupId, GetUserId(), CanEdit, cancellationToken);

        if (result.Succeeded) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;

        return RedirectToPage("/Dashboard/AccessRightSetup", new { roleDashboard, groupId, permissionEditor = CurrentModuleSlug });
    }

    // --------------------------------------------------------------- helpers

    private async Task<IActionResult?> ResolveAccessAsync(
        string roleDashboard, CancellationToken cancellationToken)
    {
        if (EditorScope is not ("company" or "platform")) return Forbid();
        if (string.Equals(RouteData.Values["permissionEditor"]?.ToString(), "platform-access-rights", StringComparison.OrdinalIgnoreCase))
        {
            if (db?.CompanyAuthorizationEnabled != true) return Forbid();
            EditorScope = "platform";
        }
        var platform = db?.CompanyAuthorizationEnabled == true && EditorScope == "platform";
        if (db != null) db.PlatformPermissionEditor = platform;
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User,
                platform ? "platform-access-rights" : "access-right-setup", cancellationToken);
            if (access is null) return Forbid();
            if (db?.CompanyAuthorizationEnabled == true && access.ModuleCode != (platform ? "ACCESS_RIGHT_SETUP" : "COMPANY_ACCESS_RIGHT_SETUP")) return Forbid();
            CanEdit = access.CanEdit;
            return null;
        }

        if (!AccessRightSetupPermissions.CanOpen(roleCode)) return Forbid();
        CanEdit = AccessRightSetupPermissions.CanEdit(roleCode);
        return null;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Groups = await accessRightService.GetGroupsAsync(cancellationToken);

        if (GroupId is { } id)
        {
            Matrix = await accessRightService.GetMatrixAsync(id, cancellationToken);
            if (Matrix is null) GroupId = null;
        }
    }

    private long? GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;
}
