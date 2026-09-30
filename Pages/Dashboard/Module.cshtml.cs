using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ModuleModel(
    IRoleDashboardCatalog catalog,
    IRoleDashboardResolver dashboardResolver
) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public DashboardModuleMatch Module { get; private set; } = null!;
    public string ActiveModuleSlug { get; private set; } = string.Empty;

    public IActionResult OnGet(string roleDashboard, string moduleSlug)
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = catalog.FindByRoleCode(roleCode)!;
        if (Definition is null)
            return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return LocalRedirect(dashboardResolver.Resolve(roleCode));
        }

        // Store active navigation state
        ActiveModuleSlug = moduleSlug;
        ViewData["ActiveModule"] = moduleSlug;
        ViewData["RoleDashboard"] = roleDashboard;

        if (
            moduleSlug.Equals("company", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"
        )
        {
            return RedirectToPage(
                "/Dashboard/Company",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (
            moduleSlug.Equals("branch-site", StringComparison.OrdinalIgnoreCase)
            && roleCode
                is "SYSTEM_DEVELOPER"
                    or "SUPER_ADMIN"
                    or "HR_MANAGER"
                    or "MANAGER_SUPERVISOR"
        )
        {
            return RedirectToPage(
                "/Dashboard/BranchSite",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        //general access
        if (moduleSlug.Equals("my-leave", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Leave/MyLeave",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (moduleSlug.Equals("team-leave", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Leave/TeamLeave",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (moduleSlug.Equals("my-payslip", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/MyPayslip",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (moduleSlug.Equals("payroll-records", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/PayrollRecords",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (moduleSlug.Equals("overtime-claims", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/OvertimeClaim",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (moduleSlug.Equals("allowance-deductions", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/AllowanceDeduction",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        //sys admin, hr manager, manager supervisor can  access
        if (
            moduleSlug.Equals("leave-approval", StringComparison.OrdinalIgnoreCase)
            && roleCode
                is "SYSTEM_DEVELOPER"
                    or "SUPER_ADMIN"
                    or "HR_MANAGER"
                    or "MANAGER_SUPERVISOR"
        )
        {
            return RedirectToPage(
                "/Leave/LeaveApproval",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (
            moduleSlug.Equals("leave-setup", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"
        )
        {
            return RedirectToPage(
                "/Leave/LeaveSetup",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (
            moduleSlug.Equals("allowance-deduction-admin", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"
        )
        {
            return RedirectToPage(
                "/Payroll/AllowanceDeductionAdmin",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (
            moduleSlug.Equals("holiday-calendar", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"
        )
        {
            return RedirectToPage(
                "/Leave/HolidayCalendar",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        // Open to every authenticated role: PayrollRunModel itself shows the
        // full admin workflow to SYSTEM_DEVELOPER/SUPER_ADMIN/HR_MANAGER and
        // a read-only "confirm my payslip" view to everyone else.
        if (moduleSlug.Equals("payroll-run", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/PayrollRun",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (
            moduleSlug.Equals("payroll-setup", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"
        )
        {
            return RedirectToPage(
                "/Payroll/PayrollSetup",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        if (
            moduleSlug.Equals("payroll-audit", StringComparison.OrdinalIgnoreCase)
            && roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN" or "HR_MANAGER"
        )
        {
            return RedirectToPage(
                "/Payroll/PayrollAudit",
                new { roleDashboard, activeModule = moduleSlug }
            );
        }

        Module = catalog.FindModule(roleCode, moduleSlug)!;
        if (Module is null)
            return Forbid();

        ViewData["ActiveGroup"] = Module.Group.Title;
        ViewData["ActiveModuleTitle"] = Module.Item.Title;

        return Page();
    }
}
