using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RoleModel(
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public string Email { get; private set; } = string.Empty;
    public string UserId { get; private set; } = string.Empty;
    public string? EmployeeId { get; private set; }
    public int ModuleCount { get; private set; }
    public int PageCount { get; private set; }

    public IActionResult OnGet(string roleDashboard)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = catalog.FindByRoleCode(roleCode)!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        Email = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "Unknown";
        UserId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "Unknown";
        EmployeeId = User.FindFirstValue("employee_id");
        ModuleCount = Definition.Groups.Count;
        PageCount = Definition.Groups.Sum(group => group.Items.Count(item => !item.IsSection));
        return Page();
    }
}
