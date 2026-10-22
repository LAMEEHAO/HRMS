using System.Security.Claims;

namespace HrmsLogin.Services;

public sealed record AddEmployeeAccess(bool IsSystemAccount, bool CanCreate, bool CanViewSensitive)
{
    public bool Allowed => IsSystemAccount || (CanCreate && CanViewSensitive);
    public static readonly AddEmployeeAccess None = new(false, false, false);

    // Shared by the creation endpoint and menu visibility; a View-only grant cannot open this form.
    public static AddEmployeeAccess FromModule(ModuleAccess? access) =>
        access is null || access.DataScope is "SELF" or "TEAM"
            ? None : new(false, access.CanCreate, access.CanViewSensitive);
}

/// <summary>
/// Decides who may use the Add Employee page. System accounts (Navigation:SystemAccountRoleCodes,
/// by default SYSTEM_DEVELOPER and SUPER_ADMIN) are always allowed; the rule itself lives
/// centrally in <see cref="NavigationPermissionService"/>. Everyone else needs Create and
/// View sensitive on the add-employee module from Access Right Setup, on a module whose
/// data scope is not SELF or TEAM (a company-wide hire cannot be granted that way).
/// </summary>
public sealed class AddEmployeeAccessService(INavigationPermissionService navigation)
{
    public const string ModuleSlug = "add-employee";

    public async Task<AddEmployeeAccess> ResolveAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetCompanyId() is null) return AddEmployeeAccess.None;
        // Checked before the module lookup so a system account keeps access even when
        // the add-employee module row is missing or inactive (for example before 031).
        if (await navigation.IsSystemAccountAsync(user, ct)) return new(true, true, true);

        var access = await navigation.GetModuleAccessAsync(user, ModuleSlug, ct);
        return AddEmployeeAccess.FromModule(access);
    }
}
