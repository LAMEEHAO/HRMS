using Microsoft.AspNetCore.Authentication;

namespace HrmsLogin.Services;

/// <summary>
/// Enforces database-driven module visibility for implemented dashboard pages,
/// including direct URLs that do not pass through the generic Module Razor Page.
/// The page's own role checks remain in place as a second, business-level gate.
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
            ["/Dashboard/UserAccessGroupSetup"] = "user-access-group-setup"
        };

    public async Task InvokeAsync(HttpContext context, INavigationPermissionService navigation)
    {
        var requestPath = (context.Request.Path.Value ?? string.Empty).TrimEnd('/');

        if (navigation.IsDatabaseDriven &&
            context.User.Identity?.IsAuthenticated == true &&
            PageModules.TryGetValue(requestPath, out var moduleSlug))
        {
            var access = await navigation.GetModuleAccessAsync(
                context.User,
                moduleSlug,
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
