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

        if (moduleSlug.Equals("my-leave", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("apply-leave", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("my-leave-applications", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("my-leave-balance", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("my-leave-history", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/MyLeave");
        }

        if (moduleSlug.Equals("leave-approval", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER" or "MANAGER_SUPERVISOR")
        {
            return RedirectToPage("/Leave/LeaveApproval");
        }

        if (moduleSlug.Equals("leave-types", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER")
        {
            return RedirectToPage("/Leave/LeaveSetup");
        }

        Module = catalog.FindModule(roleCode, moduleSlug)!;
        return Module is null ? Forbid() : Page();
    }
}
