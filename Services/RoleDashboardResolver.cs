namespace HrmsLogin.Services;

public interface IRoleDashboardResolver
{
    string Resolve(string roleCode);
}

public sealed class RoleDashboardResolver(IRoleDashboardCatalog catalog) : IRoleDashboardResolver
{
    public string Resolve(string roleCode)
    {
        var definition = catalog.FindByRoleCode(roleCode);
        return definition is null ? "/Dashboard" : $"/Dashboard/{definition.Slug}";
    }
}
