using System.Security.Claims;

namespace HrmsLogin.Services;

/// <summary>
/// Page-level checks for the payroll pages. Most of them used to test for fixed role names, so a
/// user who had been given the module in Access Right Setup could open the page but got
/// "Forbidden" on every action. Database-driven grants are authoritative; named roles are
/// a fallback only for the legacy, non-database-driven navigation mode.
/// </summary>
public static class PayrollPageAccess
{
    public static async Task<bool> HasAsync(
        INavigationPermissionService? navigation,
        ClaimsPrincipal user,
        string moduleSlug,
        Func<ModuleAccess, bool> right,
        CancellationToken cancellationToken,
        params string[] roles
    )
    {
        if (user.Identity?.IsAuthenticated != true)
            return false;
        if (navigation?.IsDatabaseDriven != true)
            return roles.Any(user.IsInRole);
        var access = await navigation.GetModuleAccessAsync(user, moduleSlug, cancellationToken);
        return access is not null && (access.IsSystemAccount || right(access));
    }
}
