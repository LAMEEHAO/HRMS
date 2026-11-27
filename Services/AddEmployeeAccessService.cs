using System.Security.Claims;

namespace HrmsLogin.Services;

public sealed record AddEmployeeAccess(bool IsSystemAccount, bool Allowed)
{
    public static readonly AddEmployeeAccess None = new(false, false);
}

/// <summary>Controls manual and Excel employee creation from the company Employee List.</summary>
public sealed class AddEmployeeAccessService(INavigationPermissionService navigation)
{
    public const string ModuleSlug = "employee-list";

    public async Task<AddEmployeeAccess> ResolveAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetCompanyId() is null) return AddEmployeeAccess.None;

        var access = await navigation.GetModuleAccessAsync(user, ModuleSlug, ct);
        return access is null || access.DataScope is not ("COMPANY" or "ORGANIZATION")
            ? AddEmployeeAccess.None
            : new(access.IsSystemAccount, access.CanCreate && (!access.IsSystemAccount || access.HasSavedCreate));
    }
}
