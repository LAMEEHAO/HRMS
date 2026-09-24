using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RoleModel(
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public string Email { get; private set; } = string.Empty;
    public long UserId { get; private set; }
    public long? EmployeeId { get; private set; }
    public int ModuleCount { get; private set; }
    public int PageCount { get; private set; }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, CancellationToken cancellationToken)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Unknown";
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        UserId = userId;
        EmployeeId = long.TryParse(User.FindFirstValue("employee_id"), out var employeeId) ? employeeId : null;
        ModuleCount = Definition.Groups.Count;
        PageCount = Definition.Groups.Sum(group => group.Items.Count(item => !item.IsSection));
        return Page();
    }
}
