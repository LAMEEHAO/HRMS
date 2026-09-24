using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize(Roles = "SYSTEM_DEVELOPER,SUPER_ADMIN")]
public sealed class UserAccessGroupSetupModel(
    IUserAccessGroupService accessService,
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;

    public IReadOnlyList<UserAccessListItem> Users { get; private set; } = [];
    public UserAccessDetail? Selected { get; private set; }
    public bool CanEdit { get; private set; }

    [BindProperty(SupportsGet = true)]
    public long? UserId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [TempData] public string? SuccessMessage { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    // ------------------------------------------------------------------ GET

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var gate = ResolveAccess(roleDashboard);
        if (gate is not null) return gate;

        await LoadAsync(cancellationToken);
        return Page();
    }

    // ----------------------------------------------------------------- POST

    public async Task<IActionResult> OnPostSaveAsync(
        string roleDashboard, long userId, long[]? groupIds, long? primaryGroupId,
        CancellationToken cancellationToken)
    {
        var gate = ResolveAccess(roleDashboard);
        if (gate is not null) return gate;

        var result = await accessService.SetUserGroupsAsync(
            userId, groupIds ?? [], primaryGroupId, GetUserId(), CanEdit, cancellationToken);

        if (result.Succeeded) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;

        return RedirectToPage("/Dashboard/UserAccessGroupSetup",
            new { roleDashboard, userId, search = Search });
    }

    // --------------------------------------------------------------- helpers

    private IActionResult? ResolveAccess(string roleDashboard)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = catalog.FindByRoleCode(roleCode)!;
        if (Definition is null) return Forbid();

        if (!AccessRightSetupPermissions.CanOpen(roleCode)) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        CanEdit = AccessRightSetupPermissions.CanEdit(roleCode);
        return null;
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        Users = await accessService.GetUsersAsync(Search, cancellationToken);

        if (UserId is { } id)
        {
            Selected = await accessService.GetUserAsync(id, cancellationToken);
            if (Selected is null) UserId = null;
        }
    }

    private long? GetUserId() =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ? userId : null;
}
