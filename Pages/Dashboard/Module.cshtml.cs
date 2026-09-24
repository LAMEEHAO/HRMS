using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ModuleModel(
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public DashboardModuleMatch Module { get; private set; } = null!;

    public IActionResult OnGet(string roleDashboard, string moduleSlug)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = catalog.FindByRoleCode(roleCode)!;
        if (Definition is null) return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        if (moduleSlug.Equals("company", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")
        {
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }

        if (moduleSlug.Equals("branch-site", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")
        {
            return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
        }

        if (moduleSlug.Equals("department", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")
        {
            return RedirectToPage("/Dashboard/Department", new { roleDashboard });
        }

        if (moduleSlug.Equals("position", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")
        {
            return RedirectToPage("/Dashboard/Position", new { roleDashboard });
        }

        if (moduleSlug.Equals("job-grade", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")
        {
            return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
        }

        if (moduleSlug.Equals("hr-reference-data", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")
        {
            return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
        }

        Module = catalog.FindModule(roleCode, moduleSlug)!;
        return Module is null ? Forbid() : Page();
    }
}
