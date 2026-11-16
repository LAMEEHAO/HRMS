using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public class TeamDirectoryMenuTests
{
    [Theory]
    [InlineData("TEAM_EMPLOYMENT_INFORMATION")]
    [InlineData("TEAM_CONTACT_INFORMATION")]
    public void Consolidated_team_entries_are_hidden_from_module_setup(string code)
    {
        Assert.False(ModuleCatalogPolicy.IsVisibleInSetup(code, true));
        Assert.False(ModuleCatalogPolicy.IsVisibleInSetup(code, false));
    }

    [Fact]
    public void Team_employee_list_remains_configurable()
    {
        Assert.True(ModuleCatalogPolicy.IsVisibleInSetup("TEAM_EMPLOYEE_LIST", true));
        Assert.True(ModuleCatalogPolicy.IsVisibleInSetup("EMPLOYEE_LIST", true));
    }
}
