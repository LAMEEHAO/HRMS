using System.Security.Claims;

namespace HrmsLogin.Services;

public sealed record AddEmployeeAccess(bool IsSystemAccount, bool CanCreate, bool CanViewSensitive)
{
    public bool Allowed => CanCreate && CanViewSensitive;
    public static readonly AddEmployeeAccess None = new(false, false, false);

    // Shared by the creation endpoint and menu visibility; a View-only grant cannot open this form.
    public static AddEmployeeAccess FromModule(ModuleAccess? access) =>
        access is null || access.DataScope is "SELF" or "TEAM"
            ? None : new(false, access.CanCreate, access.CanViewSensitive);
}

/// <summary>
/// Decides who may use the Add Employee page. Access requires Create and
/// View sensitive on the add-employee module from Access Right Setup, on a module whose
/// data scope is not SELF or TEAM (a company-wide hire cannot be granted that way).
/// </summary>
public sealed class AddEmployeeAccessService(INavigationPermissionService navigation)
{
    public const string ModuleSlug = "add-employee";

    public async Task<AddEmployeeAccess> ResolveAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetCompanyId() is null) return AddEmployeeAccess.None;

        var access = await navigation.GetModuleAccessAsync(user, ModuleSlug, ct);
        return AddEmployeeAccess.FromModule(access);
    }
}
