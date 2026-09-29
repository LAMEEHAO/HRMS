using HrmsLogin.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Enforces database-driven module visibility for implemented dashboard pages,
/// including direct URLs that do not pass through the generic Module Razor Page.
/// Individual page handlers use the same resolved capability flags for Create,
/// Edit and other mutations, so sidebar visibility and direct access agree.
/// </summary>
public sealed class DatabaseNavigationAccessMiddleware(RequestDelegate next)
{
    private static readonly IReadOnlyDictionary<string, string> PageModules =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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
            ["/Dashboard/CompanyAccessSetup"] = "company-access-setup"
        };

    public async Task InvokeAsync(
        HttpContext context,
        INavigationPermissionService navigation,
        HrmsDbContext db)
    {
        var requestPath = (context.Request.Path.Value ?? string.Empty).TrimEnd('/');
        var razorPage = context.Request.RouteValues.TryGetValue("page", out var pageValue)
            ? pageValue?.ToString()
            : null;
        var protectedPage = !string.IsNullOrWhiteSpace(razorPage) ? razorPage : requestPath;

        var moduleSlug = protectedPage is not null && PageModules.TryGetValue(protectedPage, out var mappedSlug)
            ? mappedSlug
            : string.Equals(protectedPage, "/Dashboard/Module", StringComparison.OrdinalIgnoreCase)
                ? context.Request.RouteValues["moduleSlug"]?.ToString()
                : null;

        if (navigation.IsDatabaseDriven &&
            context.User.Identity?.IsAuthenticated == true &&
            !string.IsNullOrWhiteSpace(moduleSlug))
        {
            var workspaceScope = await db.Modules.AsNoTracking()
                .Where(module => module.RouteSlug == moduleSlug
                    && module.IsActive && module.DeletedAt == null)
                .Select(module => module.WorkspaceScope)
                .SingleOrDefaultAsync(context.RequestAborted);

            var isGlobal = context.User.IsGlobalWorkspace();
            var needsCompany = workspaceScope is "COMPANY_ONLY" or "TEAM";
            var needsGlobal = workspaceScope == "GLOBAL_ONLY";
            if ((isGlobal && needsCompany) || (!isGlobal && needsGlobal))
            {
                var returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
                var notice = needsCompany ? "company-required" : "global-required";
                context.Response.Redirect(
                    $"/ChooseCompany?scopeNotice={notice}&returnUrl={Uri.EscapeDataString(returnUrl)}");
                return;
            }

            var access = await navigation.GetModuleAccessAsync(
                context.User,
                moduleSlug!,
                context.RequestAborted);

            if (access is null)
            {
                await context.ForbidAsync();
                return;
            }
        }

        await next(context);
    }
}
