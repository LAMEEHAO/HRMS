using System.Security.Claims;

namespace HrmsLogin.Services;

/// <summary>
/// Page-level checks for the payroll pages. Most of them used to test for fixed role names, so a
/// user who had been given the module in Access Right Setup could open the page but got
/// "Forbidden" on every action. The named roles keep their access; in addition, the right the user
/// holds on the page's module (Edit, Approve, Delete ...) now counts.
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
        if (roles.Any(user.IsInRole))
            return true;
        if (navigation is null)
            return false;
        var access = await navigation.GetModuleAccessAsync(user, moduleSlug, cancellationToken);
        return access is not null && right(access);
    }
}
