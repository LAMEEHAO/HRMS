using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ModuleModel(
    IRoleDashboardCatalog catalog,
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

        if (moduleSlug == "calculation-guide")
            return RedirectToPage("/Dashboard/CalculationGuide", new { roleDashboard });

        if (moduleSlug is CommunicationsService.Announcements or CommunicationsService.Circulars)
            return RedirectToPage(
                "/Dashboard/Communications",
                new { roleDashboard, section = moduleSlug }
            );

        if (
            moduleSlug.Equals(
                DashboardCarouselService.ModuleSlug,
                StringComparison.OrdinalIgnoreCase
            )
        )
            return RedirectToPage("/Dashboard/CarouselSetup", new { roleDashboard });

        // Preserve the original sidebar/bookmark URL; the destination enforces live HR access.
        if (moduleSlug.Equals("360-appraisal", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Dashboard/Feedback",
                new { roleDashboard, section = "appraisal-360" }
            );

        // The target page checks Create permission on Employee List.
        if (moduleSlug.Equals("add-employee", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/AddEmployee", new { roleDashboard });

        if (RetiredModuleSlugs.IsTeamProfile(moduleSlug))
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = "team" });

        // The Employee Profile pages were retired; Employee List -> View details shows
        // every section. Employee List performs its own access check.
        if (RetiredModuleSlugs.IsEmployeeProfile(moduleSlug))
            return RedirectToPage(
                "/Dashboard/EmployeeList",
                new { roleDashboard, scope = "company" }
            );

        // The former promotion, transfer, department/position and history links all
        // opened this same workflow. Canonicalize old bookmarks before looking up
        // their now-inactive module rows.
        if (
            moduleSlug.Equals(
                RetiredModuleSlugs.EmploymentManagementSlug,
                StringComparison.OrdinalIgnoreCase
            ) || RetiredModuleSlugs.IsEmploymentManagement(moduleSlug)
        )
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

        if (moduleSlug.Equals("my-interviews", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/MyInterviews", new { roleDashboard });

        // Recruitment stages and setup pages have dedicated stage modules.
        // Canonicalize legacy bookmarks and route stage modules to their dedicated pages.
        if (
            RecruitmentModuleSlugs.IsStageSlug(moduleSlug)
            || RecruitmentModuleSlugs.IsLegacySlug(moduleSlug)
        )
        {
            if (
                RecruitmentModuleSlugs.TryResolveRedirect(
                    moduleSlug,
                    null,
                    out var targetPage,
                    out var routeValues
                )
            )
            {
                var dict = new RouteValueDictionary(routeValues)
                {
                    ["roleDashboard"] = roleDashboard,
                };
                return RedirectToPage(targetPage, dict);
            }
        }

        // Access comes from the user's groups in role_module_permissions only; no
        // role code is hardcoded here, so custom user groups work like built-in ones.
        Access = await navigation.GetModuleAccessAsync(User, moduleSlug, cancellationToken);
        if (Access is null)
            return Forbid();
        if (moduleSlug.Equals(EmailTemplateAdminService.Slug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/EmailTemplates", new { roleDashboard });
        if (moduleSlug == EmailTemplateAdminService.CompanySlug)
            return RedirectToPage("/Dashboard/CompanyEmailTemplates", new { roleDashboard });

        if (moduleSlug == "compensation-reviews")
            return RedirectToPage("/Dashboard/CompensationReviews", new { roleDashboard });

        if (AppraisalAuthorization.FeedbackSlugs.Contains(moduleSlug))
            return RedirectToPage(
                "/Dashboard/Feedback",
                new { roleDashboard, section = moduleSlug }
            );

        if (AppraisalTaskService.IsCalendar(moduleSlug))
            return RedirectToPage(
                "/Dashboard/TaskCalendar",
                new { roleDashboard, section = moduleSlug }
            );

        if (AppraisalAuthorization.Slugs.Contains(moduleSlug))
            return RedirectToPage(
                "/Dashboard/Appraisals",
                new { roleDashboard, section = moduleSlug }
            );
        if (
            moduleSlug.Equals("learning-audit-trail", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("learning-audit", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("training-audit", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/Audit", new { roleDashboard });
        }

        if (moduleSlug.Equals("shared-course-library", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Learning/SharedLibrary", new { roleDashboard });
        }

        if (AuditTrailCatalog.Find(moduleSlug) is { Reused: false })
            return RedirectToPage(
                "/Dashboard/AuditTrail",
                new { roleDashboard, auditModule = moduleSlug }
            );

        if (moduleSlug.Equals(AssetExitClearanceService.Slug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/AssetExitClearance", new { roleDashboard });

        if (AssetService.Sections.ContainsKey(moduleSlug))
            return RedirectToPage("/Dashboard/Assets", new { roleDashboard, section = moduleSlug });

        if (moduleSlug.Equals("company", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/Company", new { roleDashboard });
        }

        if (
            moduleSlug.Equals(CompanyBrowseAccess.DirectorySlug, StringComparison.OrdinalIgnoreCase)
        )
            return RedirectToPage("/Dashboard/CompanyDirectory", new { roleDashboard });
        if (moduleSlug.Equals(CompanyBrowseAccess.MineSlug, StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Dashboard/MyCompanies", new { roleDashboard });

        if (moduleSlug.Equals("branch-site", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/BranchSite", new { roleDashboard });
        }

        if (moduleSlug.Equals("department", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/Department", new { roleDashboard });
        }

        if (moduleSlug.Equals("position", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/Position", new { roleDashboard });
        }

        if (moduleSlug.Equals("job-grade", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/JobGrade", new { roleDashboard });
        }

        if (moduleSlug.Equals("hr-reference-data", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/HrReferenceData", new { roleDashboard });
        }

        if (moduleSlug.Equals("module-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/ModuleSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("user-group-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/UserGroupSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("access-right-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Dashboard/AccessRightSetup",
                new { roleDashboard, permissionEditor = "access-right-setup" }
            );
        }
        if (moduleSlug.Equals("platform-access-rights", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Dashboard/AccessRightSetup",
                new { roleDashboard, permissionEditor = "platform-access-rights" }
            );
        if (moduleSlug.Equals("system-parameter-global", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Dashboard/SystemParameterSetup",
                new { roleDashboard, ParameterScope = "global" }
            );
        if (moduleSlug.Equals("system-parameter-company", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Dashboard/SystemParameterSetup",
                new { roleDashboard, ParameterScope = "company" }
            );

        if (moduleSlug.Equals("user-access-group-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/UserAccessGroupSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("system-parameter-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/SystemParameterSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("company-access-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/CompanyAccessSetup", new { roleDashboard });
        }

        if (moduleSlug.Equals("employee-list", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Dashboard/EmployeeList",
                new { roleDashboard, scope = "company" }
            );
        }

        if (moduleSlug.Equals("team-employee-list", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = "team" });
        }

        // Learning (LMS) navigation redirects
        if (
            moduleSlug.Equals("course-catalogue", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("recommend-training", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/Catalog", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("my-training", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("my-enrollment", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("my-training-progress", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("my-training-history", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/MyTraining", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("courses-training", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("training-assignment", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("enrollment", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("course-index", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/Manage", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("learning-assign-users", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("assign-users", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/AssignUsers", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("team-training", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("team-training-progress", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/TeamTraining", new { roleDashboard });
        }

        if (
            moduleSlug.Equals("training-records", StringComparison.OrdinalIgnoreCase)
            || moduleSlug.Equals("training-progress", StringComparison.OrdinalIgnoreCase)
        )
        {
            return RedirectToPage("/Learning/Records", new { roleDashboard });
        }

        var lifecycleAction = moduleSlug.ToLowerInvariant() switch
        {
            "assignment-transfer"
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
                    : moduleSlug,
                }
            );

        //Leave
        if (moduleSlug.Equals("my-leave", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/MyLeave", new { roleDashboard, scope = "own" });
        }

        if (moduleSlug.Equals("apply-leave", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Leave/MyLeave", new { roleDashboard, apply = "true" });

        if (moduleSlug.Equals("my-leave-balance", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Leave/MyLeave", null, new { roleDashboard }, "leave-balances");

        if (moduleSlug.Equals("my-leave-applications", StringComparison.OrdinalIgnoreCase) ||
            moduleSlug.Equals("my-leave-history", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Leave/MyLeave", null, new { roleDashboard }, "leave-history");

        if (moduleSlug.Equals("leave-applications", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Leave/LeaveRecord", new { roleDashboard, scope = "full" });

        if (moduleSlug.Equals("my-approvals", StringComparison.OrdinalIgnoreCase))
        {
            if (await navigation.GetModuleAccessAsync(User, "claim-approval", cancellationToken) is not null)
                return RedirectToPage("/Approvals/ClaimApproval", new { roleDashboard });
            if (await navigation.GetModuleAccessAsync(User, "leave-approval", cancellationToken) is not null)
                return RedirectToPage("/Leave/LeaveApproval", new { roleDashboard });
            return Forbid();
        }

        if (moduleSlug.Equals("team-leave", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/TeamLeave", new { roleDashboard, scope = "team" });
        }

        if (moduleSlug.Equals("company-calendar", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/CompanyCalendar", new { roleDashboard, scope = "team" });
        }

        if (moduleSlug.Equals("leave-approval", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/LeaveApproval", new { roleDashboard, scope = "full" });
        }

        if (moduleSlug.Equals("leave-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/LeaveSetup", new { roleDashboard, scope = "full" });
        }
        if (moduleSlug.Equals("fiscal-year-setup", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/FiscalYearSetup", new { roleDashboard, scope = "full" });
        }
        if (moduleSlug.Equals("department-shifts", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/ShiftSetup", new { roleDashboard, scope = "full" });
        }

        if (moduleSlug.Equals("leave-records", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/LeaveRecord", new { roleDashboard, scope = "full" });
        }

        if (moduleSlug.Equals("epf-schedules", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/EpfSchedules", new { roleDashboard, scope = "Full" });
        }

        if (moduleSlug.Equals("payroll-ea-form", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/EaForms", new { roleDashboard, scope = "Own" });
        }

        if (moduleSlug.Equals("my-ea-form", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/MyEaForm", new { roleDashboard, scope = "own" });
        }

        if (moduleSlug.Equals("employee-leave-balances", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/LeaveSetup", new { roleDashboard, tab = "balances" });
        }

        //Payroll
        if (moduleSlug.Equals("my-payslip", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/MyPayslip", new { roleDashboard, scope = "own" });
        }

        if (moduleSlug.Equals("my-payroll", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/MyPayroll", new { roleDashboard, scope = "own" });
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
            return RedirectToPage("/Payroll/PayrollAudit", new { roleDashboard });
        }

        if (moduleSlug.Equals("payroll-records", StringComparison.OrdinalIgnoreCase) ||
            moduleSlug.Equals("payslips", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PayrollRecords", new { roleDashboard, scope = "Full" });
        }

        if (moduleSlug.Equals("bonus", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/RewardAssignment",
                new { roleDashboard, scope = "Own" }
            );
        }

        if (moduleSlug.Equals("salary-information", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/RewardAssignment", new { roleDashboard, tab = "salary" });

        if (moduleSlug.Equals("allowance-deduction-admin", StringComparison.OrdinalIgnoreCase) ||
            moduleSlug.Equals("allowances-deductions", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/AllowanceDeductionAdmin",
                new { roleDashboard, scope = "Full" }
            );
        }

        if (moduleSlug.Equals("overtime-approval", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(
                "/Payroll/OvertimeApproval",
                new { roleDashboard, scope = "Full" }
            );
        }
        if (moduleSlug.Equals("socso-schedules", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/SocsoSchedules", new { roleDashboard });
        if (moduleSlug.Equals("eis-schedules", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/EisSchedules", new { roleDashboard });

        if (moduleSlug.Equals("approval-backups", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Approvals/ApprovalBackups",
                new { roleDashboard, scope = "own" }
            );

        if (moduleSlug.Equals("pcb-tax-tables", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/TaxTables", new { roleDashboard, scope = "Full" });
        }
        if (moduleSlug.Equals(RetiredModuleSlugs.MyTaxReliefs, StringComparison.OrdinalIgnoreCase))
            return NotFound();
        if (moduleSlug.Equals("pcb-claims", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PcbClaims", new { roleDashboard, scope = "Full" });
        }

        if (moduleSlug.Equals("pcb-profiles", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Payroll/PcbProfiles", new { roleDashboard, scope = "Full" });
        }
        if (moduleSlug.Equals("leave-setup-audit", StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage("/Leave/LeaveSetupAudit", new { roleDashboard });
        }

        if (moduleSlug.Equals("approval-setup", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Approvals/ApprovalSetup",
                new { roleDashboard, scope = "full" }
            );
        if (moduleSlug.Equals("leave-approval-setup", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Approvals/LeaveApprovalSetup",
                new { roleDashboard, scope = "full" }
            );
        if (moduleSlug.Equals("payroll-approval-setup", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Approvals/PayrollApprovalSetup",
                new { roleDashboard, scope = "full" }
            );
        if (moduleSlug.Equals("claim-approval", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Approvals/ClaimApproval", new { roleDashboard, scope = "own" });

        if (moduleSlug.Equals("employee-epf", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/EmployeeEPF", new { roleDashboard, scope = "own" });

        if (moduleSlug.Equals("employee-tabung-haji", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Payroll/EmployeeTabungHaji",
                new { roleDashboard, scope = "own" }
            );

        // Accounting (purchase and sales documents). Each page checks its own module rights.
        if (AccountingRoutes.TryResolve(moduleSlug, out var accountingTarget))
        {
            var accountingValues = new RouteValueDictionary { ["roleDashboard"] = roleDashboard };
            foreach (var (key, value) in accountingTarget.Query)
                accountingValues[key] = value;

            return RedirectToPage(accountingTarget.Page, accountingValues);
        }

        if (moduleSlug.Equals("acc-send-po", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Accounting/SendPurchaseOrder",
                new { roleDashboard, scope = "own" }
            );

        if (moduleSlug.Equals("acc-items", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Accounting/Items", new { roleDashboard, scope = "own" });

        if (moduleSlug.Equals("acc-delivery-orders", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Accounting/StockDocuments",
                new
                {
                    kind = "DO",
                    roleDashboard,
                    scope = "own",
                }
            );
        if (moduleSlug.Equals("acc-goods-received", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Accounting/StockDocuments",
                new
                {
                    kind = "GRN",
                    roleDashboard,
                    scope = "own",
                }
            );
        if (moduleSlug.Equals("acc-generate-invoice", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(
                "/Accounting/GenerateInvoice",
                new { roleDashboard, scope = "own" }
            );
        //If no page rendered
        if (moduleSlug.Equals("my-claims", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/MyClaims", new { roleDashboard, scope = "own" });
        if (moduleSlug.Equals("claims-approval", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/ClaimsApproval", new { roleDashboard, scope = "Full" });
        if (moduleSlug.Equals("payroll-carry-over", StringComparison.OrdinalIgnoreCase))
            return RedirectToPage("/Payroll/CarryOver", new { roleDashboard, scope = "Full" });
        var myProfileSection = ResolveMyProfileSection(moduleSlug);
        if (myProfileSection is not null)
        {
            return RedirectToPage(
                "/Dashboard/MyProfile",
                new { roleDashboard, section = myProfileSection }
            );
        }

        Module = FindModule(moduleSlug)!;
        return Module is null ? Forbid() : Page();
    }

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
            "my-skills" => "skills",
            _ => null,
        };

    private DashboardModuleMatch? FindModule(string moduleSlug)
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

        return null;
    }
}
