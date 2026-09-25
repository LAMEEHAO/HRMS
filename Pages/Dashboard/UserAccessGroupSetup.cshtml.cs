using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class UserAccessGroupSetupModel(
    IUserAccessGroupService accessService,
    INavigationPermissionService navigation,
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
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;

        await LoadAsync(cancellationToken);
        return Page();
    }

    // ----------------------------------------------------------------- POST

    public async Task<IActionResult> OnPostSaveAsync(
        string roleDashboard, long userId, long[]? groupIds, long? primaryGroupId,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAccessAsync(roleDashboard, cancellationToken);
        if (gate is not null) return gate;
        if (!CanEdit) return Forbid();

        var result = await accessService.SetUserGroupsAsync(
            userId, groupIds ?? [], primaryGroupId, GetUserId(), CanEdit, cancellationToken);

        if (result.Succeeded) SuccessMessage = result.Message;
        else ErrorMessage = result.Message;

        return RedirectToPage("/Dashboard/UserAccessGroupSetup",
            new { roleDashboard, userId, search = Search });
    }

    // --------------------------------------------------------------- helpers

    private async Task<IActionResult?> ResolveAccessAsync(
        string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        if (navigation.IsDatabaseDriven)
        {
            var access = await navigation.GetModuleAccessAsync(User, "user-access-group-setup", cancellationToken);
            if (access is null) return Forbid();
            CanEdit = access.CanEdit;
            return null;
        }

        if (!AccessRightSetupPermissions.CanOpen(roleCode)) return Forbid();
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
