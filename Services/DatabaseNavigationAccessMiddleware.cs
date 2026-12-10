using Microsoft.AspNetCore.Authentication;

namespace HrmsLogin.Services;

/// <summary>
/// Enforces database-driven module visibility for implemented dashboard pages,
/// including direct URLs that do not pass through the generic Module Razor Page.
/// Individual page handlers use the same resolved capability flags for Create,
/// Edit and other mutations, so sidebar visibility and direct access agree.
/// </summary>
public sealed class DatabaseNavigationAccessMiddleware(RequestDelegate next)
{
    private static readonly IReadOnlyDictionary<string, string> PageModules = new Dictionary<
        string,
        string
    >(StringComparer.OrdinalIgnoreCase)
    {
        ["/Dashboard/CompensationReviews"] = "compensation-reviews",
        ["/Dashboard/Company"] = "company",
        ["/Dashboard/CompanyDirectory"] = CompanyBrowseAccess.DirectorySlug,
        ["/Dashboard/MyCompanies"] = CompanyBrowseAccess.MineSlug,
        ["/Dashboard/BranchSite"] = "branch-site",
        ["/Dashboard/Department"] = "department",
        ["/Dashboard/Position"] = "position",
        ["/Dashboard/JobGrade"] = "job-grade",
        ["/Dashboard/HrReferenceData"] = "hr-reference-data",
        ["/Dashboard/ModuleSetup"] = "module-setup",
        ["/Dashboard/UserGroupSetup"] = "user-group-setup",
        ["/Dashboard/AccessRightSetup"] = "access-right-setup",
        ["/Dashboard/UserAccessGroupSetup"] = "user-access-group-setup",
        ["/Dashboard/PlatformMemberships"] = "platform-memberships",
        ["/Dashboard/AddEmployee"] = AddEmployeeAccessService.ModuleSlug,
        ["/Dashboard/EmployeeImport"] = AddEmployeeAccessService.ModuleSlug,
        ["/Dashboard/SystemParameterSetup"] = "system-parameter-setup",
        ["/Dashboard/CompanyAccessSetup"] = "company-access-setup",
        ["/Leave/CompanyCalendar"] = "company-calendar",
        ["/Leave/LeaveApproval"] = "leave-approval",
        ["/Leave/LeaveRecord"] = "leave-records",
        ["/Payroll/PayrollRecords"] = "payroll-records",
        ["/Leave/LeaveSetupAudit"] = "leave-setup-audit",
        ["/Payroll/PayrollAudit"] = "payroll-audit",
        ["/Dashboard/AssetExitClearance"] = AssetExitClearanceService.Slug,
        ["/Dashboard/EmailTemplates"] = EmailTemplateAdminService.Slug,
        ["/Dashboard/CompanyEmailTemplates"] = EmailTemplateAdminService.CompanySlug,
        ["/Leave/ShiftSetup"] = "department-shifts",
        ["/Approvals/ApprovalSetup"] = "approval-setup",
        ["/Approvals/ClaimApproval"] = "claim-approval",
    };

    public async Task InvokeAsync(HttpContext context, INavigationPermissionService navigation)
    {
        var requestPath = (context.Request.Path.Value ?? string.Empty).TrimEnd('/');
        var razorPage = context.Request.RouteValues.TryGetValue("page", out var pageValue)
            ? pageValue?.ToString()
            : null;
        var protectedPage = !string.IsNullOrWhiteSpace(razorPage) ? razorPage : requestPath;

        var moduleSlug =
            protectedPage is not null && PageModules.TryGetValue(protectedPage, out var mappedSlug)
                ? mappedSlug
            : string.Equals(protectedPage, "/Dashboard/Module", StringComparison.OrdinalIgnoreCase)
                ? context.Request.RouteValues["moduleSlug"]?.ToString()
            : string.Equals(
                protectedPage,
                "/Dashboard/AuditTrail",
                StringComparison.OrdinalIgnoreCase
            )
                ? context.Request.RouteValues["auditModule"]?.ToString()
            : (
                string.Equals(
                    protectedPage,
                    "/Dashboard/Appraisals",
                    StringComparison.OrdinalIgnoreCase
                )
                || string.Equals(
                    protectedPage,
                    "/Dashboard/Feedback",
                    StringComparison.OrdinalIgnoreCase
                )
                || string.Equals(
                    protectedPage,
                    "/Dashboard/TaskCalendar",
                    StringComparison.OrdinalIgnoreCase
                )
            )
                ? context.Request.RouteValues["section"]?.ToString()
            : null;

        if (string.Equals(moduleSlug, "360-appraisal", StringComparison.OrdinalIgnoreCase))
            moduleSlug = "appraisal-360";

        // The read-only guide checks the user's appraisal access on its own page.
        // Keep links from older sidebar renders working during an app update.
        if (
            protectedPage == "/Dashboard/Module"
            && moduleSlug == "calculation-guide"
            && HttpMethods.IsGet(context.Request.Method)
        )
            moduleSlug = null;

        if (
            context
                .RequestServices.GetService<HrmsLogin.Data.HrmsDbContext>()
                ?.CompanyAuthorizationEnabled == true
        )
        {
            async Task<string> PostedScope(string name, string fallback)
            {
                if (context.Request.HasFormContentType)
                {
                    var form = await context.Request.ReadFormAsync(context.RequestAborted);
                    if (form.ContainsKey(name))
                        return form[name].ToString();
                }
                return context.Request.Query.TryGetValue(name, out var value)
                    ? value.ToString()
                    : fallback;
            }
            if (protectedPage == "/Dashboard/SystemParameterSetup")
                moduleSlug =
                    await PostedScope("ParameterScope", "company") == "global"
                        ? "system-parameter-global"
                        : "system-parameter-company";
            if (protectedPage == "/Dashboard/AccessRightSetup")
                moduleSlug =
                    string.Equals(
                        context.Request.RouteValues["permissionEditor"]?.ToString(),
                        "platform-access-rights",
                        StringComparison.OrdinalIgnoreCase
                    )
                    || await PostedScope("EditorScope", "company") == "platform"
                        ? "platform-access-rights"
                        : "access-right-setup";
        }

        // The approval setup pages open for every signed-in user and decide for themselves what to
        // show (nothing, read-only, or editable), so the middleware must not turn people away.
        if (
            string.Equals(moduleSlug, "leave-approval-setup", StringComparison.OrdinalIgnoreCase)
            || string.Equals(
                moduleSlug,
                "payroll-approval-setup",
                StringComparison.OrdinalIgnoreCase
            )
        )
            moduleSlug = null;

        // Retired Employee Profile slugs redirect to Employee List, so guard them with
        // Employee List access rather than their (now inactive) module rows.
        if (RetiredModuleSlugs.IsTeamProfile(moduleSlug))
            moduleSlug = "team-employee-list";
        if (
            RetiredModuleSlugs.IsEmployeeProfile(moduleSlug)
            || string.Equals(moduleSlug, "add-employee", StringComparison.OrdinalIgnoreCase)
        )
            moduleSlug = RetiredModuleSlugs.EmployeeListSlug;
        // The four legacy employment links now share one consolidated page. Keep old
        // bookmarks authorized against the surviving module instead of returning 403.
        if (RetiredModuleSlugs.IsEmploymentManagement(moduleSlug))
            moduleSlug = RetiredModuleSlugs.EmploymentManagementSlug;
        if (RetiredModuleSlugs.IsEmployeeExit(moduleSlug))
            moduleSlug = RetiredModuleSlugs.EmployeeExitSlug;
        // Retained bookmarks must use their destination stage's rights, not the retired
        // combined module. Dedicated form handlers enforce the same stage capability.
        if (RecruitmentModuleSlugs.IsSection(moduleSlug))
            moduleSlug = RecruitmentStageAccess.ForSection(moduleSlug!);
        if (
            string.Equals(moduleSlug, "hiring-requests", StringComparison.OrdinalIgnoreCase)
            || string.Equals(moduleSlug, "my-interviews", StringComparison.OrdinalIgnoreCase)
        )
            moduleSlug = RecruitmentStageAccess.ForSection(moduleSlug!);
        if (moduleSlug == RecruitmentModuleSlugs.Canonical)
            moduleSlug = RecruitmentModuleSlugs.Overview;
        if (moduleSlug == RecruitmentModuleSlugs.Tools)
            moduleSlug = RecruitmentModuleSlugs.Vacancies;

        if (
            navigation.IsDatabaseDriven
            && context.User.Identity?.IsAuthenticated == true
            && !string.IsNullOrWhiteSpace(moduleSlug)
        )
        {
            var access = await navigation.GetRecruitmentAccessAsync(
                context.User,
                moduleSlug!,
                context.RequestAborted
            );

            if (access is null)
            {
                await context.ForbidAsync();
                return;
            }

            if (
                string.Equals(
                    protectedPage,
                    "/Leave/CompanyCalendar",
                    StringComparison.OrdinalIgnoreCase
                ) && HttpMethods.IsPost(context.Request.Method)
            )
            {
                var handler =
                    context.Request.RouteValues["handler"]?.ToString()
                    ?? context.Request.Query["handler"].ToString();
                var allowed = handler.ToLowerInvariant() switch
                {
                    "add" => access.CanCreate,
                    "delete" => access.CanDelete,
                    "edit" or "saveshifts" => access.CanEdit,
                    _ => false,
                };
                if (!allowed)
                {
                    await context.ForbidAsync();
                    return;
                }
            }

            if (
                string.Equals(
                    protectedPage,
                    "/Leave/ShiftSetup",
                    StringComparison.OrdinalIgnoreCase
                ) && HttpMethods.IsPost(context.Request.Method)
            )
            {
                var handler =
                    context.Request.RouteValues["handler"]?.ToString()
                    ?? context.Request.Query["handler"].ToString();
                // Save creates a new shift (Id = 0) or edits one, so either right is enough.
                var allowed = handler.ToLowerInvariant() switch
                {
                    "save" => access.CanCreate || access.CanEdit,
                    "delete" => access.CanDelete,
                    _ => false,
                };
                if (!allowed)
                {
                    await context.ForbidAsync();
                    return;
                }
            }
        }

        await next(context);
    }
}
