using System.Security.Claims;

namespace HrmsLogin.Services;

/// <summary>What the current user may do on the EA form pages.</summary>
public sealed record EaRights(bool CanView, bool CanEdit, bool CanApprove, bool CanExport, bool CanViewSensitive)
{
    public static readonly EaRights None = new(false, false, false, false, false);
}

public static class EaAccess
{
    /// <summary>Module slug registered by 209_EaStatements.sql.</summary>
    public const string ModuleSlug = "payroll-ea-form";

    public const string SelfServiceSlug = "my-ea-form";

    public static async Task<EaRights> ResolveAsync(
        INavigationPermissionService? navigation,
        ClaimsPrincipal user,
        CancellationToken cancellationToken
    )
    {
        if (user.Identity?.IsAuthenticated != true)
            return EaRights.None;

        if (navigation?.IsDatabaseDriven == true)
        {
            var access = await navigation.GetModuleAccessAsync(user, ModuleSlug, cancellationToken);
            if (access is null)
                return EaRights.None;
            var system = access.IsSystemAccount;
            return new EaRights(
                true,
                system || access.CanEdit,
                system || access.CanApprove,
                system || access.CanExport,
                system || access.CanViewSensitive
            );
        }

        // Legacy, non-database-driven navigation: HR managers and super admins only.
        return user.IsInRole("HR_MANAGER") || user.IsInRole("SUPER_ADMIN")
            ? new EaRights(true, true, true, true, true)
            : EaRights.None;
    }

    /// <summary>Self-service page: any signed-in employee, unless the module is switched off for their role.</summary>
    public static async Task<bool> CanUseSelfServiceAsync(
        INavigationPermissionService? navigation,
        ClaimsPrincipal user,
        CancellationToken cancellationToken
    )
    {
        if (user.Identity?.IsAuthenticated != true)
            return false;
        if (navigation?.IsDatabaseDriven != true)
            return true;
        return await navigation.GetModuleAccessAsync(user, SelfServiceSlug, cancellationToken) is not null;
    }
}
