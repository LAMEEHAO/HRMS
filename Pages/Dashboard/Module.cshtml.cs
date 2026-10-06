using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ModuleModel(
    IRoleDashboardCatalog catalog,
    INavigationPermissionService navigation) : PageModel
    INavigationPermissionService navigation,
    IRoleDashboardResolver dashboardResolver
) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public DashboardModuleMatch Module { get; private set; } = null!;
    public ModuleAccess? Access { get; private set; }

    public async Task<IActionResult> OnGetAsync(
        string roleDashboard,
        string moduleSlug,
        CancellationToken cancellationToken
    )
    {
        var roleCode = User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        Definition = (await navigation.GetDefinitionAsync(User, cancellationToken))!;
        if (Definition is null)
            return Forbid();

        if (!Definition.Slug.Equals(roleDashboard, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Dashboard/Module",
                new { roleDashboard = Definition.Slug, moduleSlug }
            );
        }

        // The target page performs its own access check, including the rule that
        // SYSTEM_DEVELOPER and SUPER_ADMIN system accounts are always allowed.
        if (moduleSlug.Equals("add-employee", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/AddEmployee", new { roleDashboard });

        // The Employee Profile pages were retired; Employee List → View details shows
        // every section. Employee List performs its own access check.
        if (RetiredModuleSlugs.IsEmployeeProfile(moduleSlug))
            return RedirectToPage(
                "/Dashboard/EmployeeList",
                new { roleDashboard, scope = "company" }
            );

        // The former promotion, transfer, department/position and history links all
        // opened this same workflow. Canonicalize old bookmarks before looking up
        // their now-inactive module rows.
        if (RetiredModuleSlugs.IsEmploymentManagement(moduleSlug))
            return RedirectToPage(
                "/Dashboard/EmployeeLifecycle",
                new
                {
                    roleDashboard,
                    action = "assignment",
                    sourceModule = RetiredModuleSlugs.EmploymentManagementSlug,
                }
            );

        if (RetiredModuleSlugs.IsEmployeeExit(moduleSlug))
            return RedirectToPage(
                "/Dashboard/EmployeeLifecycle",
                new
                {
                    roleDashboard,
                    action = "exit",
                    sourceModule = RetiredModuleSlugs.EmployeeExitSlug,
                }
            );

        // Recruitment stages are tabs on one page. Canonicalize legacy sidebar
        // links and bookmarks before looking up their retired module rows.
        if (RecruitmentModuleSlugs.TryResolveSection(moduleSlug, out var recruitmentSection))
            return RedirectToPage("/Dashboard/Recruitment", new
            {
                roleDashboard,
                section = recruitmentSection
            });

        if (moduleSlug.Equals(RecruitmentModuleSlugs.Tools, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/RecruitmentWorkflow", new
            {
                roleDashboard,
                section = "requisitions"
            });

        if (navigation.IsDatabaseDriven)
        {
            Access = await navigation.GetModuleAccessAsync(User, moduleSlug, cancellationToken);
            if (Access is null)
                return Forbid();
        }

        if (moduleSlug is "hiring-requests" or "my-interviews")
            return RedirectToPage("/Dashboard/RecruitmentWorkflow", new { roleDashboard, section = moduleSlug });

        if (AssetService.Sections.ContainsKey(moduleSlug))
            return RedirectToPage("/Dashboard/Assets", new { roleDashboard, section = moduleSlug });

        if (moduleSlug.Equals("company", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN", "HR_MANAGER"))
        {
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("branch-site", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(
                roleCode,
                "SYSTEM_DEVELOPER",
                "SUPER_ADMIN",
                "HR_MANAGER",
                "MANAGER_SUPERVISOR"
            )
        )
        {
            return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("department", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(
                roleCode,
                "SYSTEM_DEVELOPER",
                "SUPER_ADMIN",
                "HR_MANAGER",
                "MANAGER_SUPERVISOR"
            )
        )
        {
            return RedirectToPage("/Dashboard/Department", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("position", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(
                roleCode,
                "SYSTEM_DEVELOPER",
                "SUPER_ADMIN",
                "HR_MANAGER",
                "MANAGER_SUPERVISOR"
            )
        )
        {
            return RedirectToPage("/Dashboard/Position", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("job-grade", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(
                roleCode,
                "SYSTEM_DEVELOPER",
                "SUPER_ADMIN",
                "HR_MANAGER",
                "MANAGER_SUPERVISOR"
            )
        )
        {
            return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("hr-reference-data", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN", "HR_MANAGER")
        )
        {
            return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("module-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("user-group-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Dashboard/UserGroupSetup", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("access-right-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Dashboard/AccessRightSetup", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("user-access-group-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Dashboard/UserAccessGroupSetup", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("system-parameter-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN", "HR_MANAGER")
        )
        {
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("company-access-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Dashboard/CompanyAccessSetup", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("employee-list", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN", "HR_MANAGER")
        )
        {
            return RedirectToPage(
                "/Dashboard/EmployeeList",
                new { roleDashboard, scope = "company" }
            );
        }

        if (
            moduleSlug.Equals("team-employee-list", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "MANAGER_SUPERVISOR")
        )
        {
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = "team" });
        }

        var lifecycleAction = moduleSlug.ToLowerInvariant() switch
        {
            "employment-management"
            or "assignment-transfer"
            or "promotion"
            or "department-position-change"
            or "assignment-history" => "assignment",
            "team-assignment-history" => "history",
            "employee-exit" or "resignation-termination" or "exit-details" or "clearance" => "exit",
            _ => null,
        };
        if (lifecycleAction != null)
            return RedirectToPage(
                "/Dashboard/EmployeeLifecycle",
                new
                {
                    roleDashboard,
                    action = lifecycleAction,
                    sourceModule = RetiredModuleSlugs.IsEmploymentManagement(moduleSlug)
                        ? RetiredModuleSlugs.EmploymentManagementSlug
                    : RetiredModuleSlugs.IsEmployeeExit(moduleSlug)
                        ? RetiredModuleSlugs.EmployeeExitSlug
                        : moduleSlug
            });

//Leave
        if (moduleSlug.Equals("my-leave", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/MyLeave", new { roleDashboard, scope = "own" });
        }

        if (moduleSlug.Equals("team-leave", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/TeamLeave", new { roleDashboard, scope = "team" });
        }

        if (moduleSlug.Equals("holiday-calendar", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/HolidayCalendar", new { roleDashboard, scope = "team" });
        }

        if (
            moduleSlug.Equals("leave-approval", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Leave/LeaveApproval", new { roleDashboard, scope = "full" });
        }

        if (
            moduleSlug.Equals("leave-setup", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage("/Leave/LeaveSetup", new { roleDashboard, scope = "full" });
        }

        //Payroll
        if (moduleSlug.Equals("my-payslip", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/MyPayslip", new { roleDashboard, scope = "own" });
        }

        if (moduleSlug.Equals("allowance-deductions", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/AllowanceDeduction",
                new { roleDashboard, scope = "own" }
            );
        }

        if (moduleSlug.Equals("overtime-claim", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/OvertimeClaim", new { roleDashboard, scope = "Own" });
        }

        if (moduleSlug.Equals("payroll-run", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PayrollRun", new { roleDashboard, scope = "Own" });
        }

        if (moduleSlug.Equals("payroll-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PayrollSetup", new { roleDashboard, scope = "Own" });
        }

        if (moduleSlug.Equals("payroll-audit", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PayrollAudit", new { roleDashboard, scope = "Own" });
        }

        if (moduleSlug.Equals("payroll-records", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PayrollRecords", new { roleDashboard, scope = "Full" });
        }

        if (
            moduleSlug.Equals("allowance-deduction-admin", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "SYSTEM_DEVELOPER", "SUPER_ADMIN")
        )
        {
            return RedirectToPage(
                "/Payroll/AllowanceDeductionAdmin",
                new { roleDashboard, scope = "Full" }
            );
        }

        //If no page rendered

        if (
            moduleSlug.Equals("team-employee-list", StringComparison.OrdinalIgnoreCase)
            && IsAllowed(roleCode, "MANAGER_SUPERVISOR")
        )
        {
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = "team" });
        }

        var myProfileSection = ResolveMyProfileSection(moduleSlug);
        if (myProfileSection is not null)
        {
            return RedirectToPage(
                "/Dashboard/MyProfile",
                new { roleDashboard, section = myProfileSection }
            );
        }

        Module = FindModule(roleCode, moduleSlug)!;
        return Module is null ? Forbid() : Page();
    }

    private bool IsAllowed(string roleCode, params string[] roleCodes) =>
        navigation.IsDatabaseDriven
        || roleCodes.Contains(roleCode, StringComparer.OrdinalIgnoreCase);

    private static string? ResolveMyProfileSection(string moduleSlug) =>
        moduleSlug.ToLowerInvariant() switch
        {
            "my-profile" => "employment",
            "my-employment-information" => "employment",
            "my-personal-information" => "personal",
            "my-contact-information" => "contact",
            "my-emergency-contacts" => "emergency",
            "my-bank-information" => "bank",
            "my-statutory-information" => "statutory",
            "my-dependants" => "dependants",
            "my-documents" => "documents",
            _ => null,
        };

    private DashboardModuleMatch? FindModule(string roleCode, string moduleSlug)
    {
        var topLevelItem = Definition.TopLevelItems.FirstOrDefault(x =>
            x.Slug.Equals(moduleSlug, StringComparison.OrdinalIgnoreCase)
        );
        if (topLevelItem is not null)
        {
            return new DashboardModuleMatch(
                new DashboardNavGroup("Workspace", "settings", Definition.TopLevelItems),
                topLevelItem
            );
        }

        foreach (var group in Definition.Groups)
        {
            var item = group.Items.FirstOrDefault(x =>
                !x.IsSection && x.Slug.Equals(moduleSlug, StringComparison.OrdinalIgnoreCase)
            );
            if (item is not null)
                return new DashboardModuleMatch(group, item);
        }

        return catalog.FindModule(roleCode, moduleSlug);
    }
}
