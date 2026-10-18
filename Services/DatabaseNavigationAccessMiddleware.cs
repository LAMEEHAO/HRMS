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
        ["/Dashboard/Company"] = "company",
        ["/Dashboard/BranchSite"] = "branch-site",
        ["/Dashboard/Department"] = "department",
        ["/Dashboard/Position"] = "position",
        ["/Dashboard/JobGrade"] = "job-grade",
        ["/Dashboard/HrReferenceData"] = "hr-reference-data",
        ["/Dashboard/ModuleSetup"] = "module-setup",
        ["/Dashboard/UserGroupSetup"] = "user-group-setup",
        ["/Dashboard/AccessRightSetup"] = "access-right-setup",
        ["/Dashboard/UserAccessGroupSetup"] = "user-access-group-setup",
        ["/Dashboard/SystemParameterSetup"] = "system-parameter-setup",
        ["/Dashboard/CompanyAccessSetup"] = "company-access-setup",
        ["/Leave/HolidayCalendar"] = "holiday-calendar",
        ["/Payroll/PayrollRecords"] = "payroll-records",
        ["/Leave/LeaveSetupAudit"] = "leave-setup-audit",
        ["/Leave/DepartmentShifts"] = "department-shifts",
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
            : null;

        // Retired Employee Profile slugs redirect to Employee List, so guard them with
        // Employee List access rather than their (now inactive) module rows.
        if (RetiredModuleSlugs.IsEmployeeProfile(moduleSlug))
            moduleSlug = RetiredModuleSlugs.EmployeeListSlug;
        // The four legacy employment links now share one consolidated page. Keep old
        // bookmarks authorized against the surviving module instead of returning 403.
        if (RetiredModuleSlugs.IsEmploymentManagement(moduleSlug))
            moduleSlug = RetiredModuleSlugs.EmploymentManagementSlug;
        if (RetiredModuleSlugs.IsEmployeeExit(moduleSlug))
            moduleSlug = RetiredModuleSlugs.EmployeeExitSlug;
        // All recruitment stages are tabs inside one product page. Old module
        // bookmarks are authorized against the consolidated page permission.
        if (RecruitmentModuleSlugs.IsSection(moduleSlug))
            moduleSlug = RecruitmentModuleSlugs.Canonical;
        if (
            string.Equals(moduleSlug, "hiring-requests", StringComparison.OrdinalIgnoreCase)
            || string.Equals(moduleSlug, "my-interviews", StringComparison.OrdinalIgnoreCase)
        )
            moduleSlug = RecruitmentModuleSlugs.Canonical;

        if (
            navigation.IsDatabaseDriven
            && context.User.Identity?.IsAuthenticated == true
            && !string.IsNullOrWhiteSpace(moduleSlug)
        )
        {
            var access = await navigation.GetModuleAccessAsync(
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
                    "/Leave/HolidayCalendar",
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
                    "/Leave/DepartmentShifts",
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
