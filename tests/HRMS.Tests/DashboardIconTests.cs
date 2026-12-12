using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class DashboardIconTests
{
    [Theory]
    [InlineData("PAYROLL", "wallet", "calculator")]
    [InlineData("payroll", null, "calculator")]
    [InlineData("PAYROLL", "calendar", "calendar")]
    [InlineData("PAYROLL", "calculator", "calculator")]
    [InlineData("PAYSLIP_CLAIMS", "wallet", "wallet")]
    [InlineData("CUSTOM", "wallet", "wallet")]
    [InlineData("OTHER", null, "settings")]
    [InlineData("MY_SPACE", "people", "personal-space")]
    [InlineData("MY_TEAM", "people", "team-structure")]
    [InlineData("ACCOUNTING", "wallet", "ledger")]
    [InlineData("MY_TEAM", "calendar", "calendar")]
    [InlineData("ACCOUNTING", null, "ledger")]
    public void Modules_have_distinct_defaults_and_preserve_custom_icons(string module, string? saved, string expected)
        => Assert.Equal(expected, DashboardIconCatalog.ForModule(module, saved));

    [Fact]
    public void Calculator_is_available_in_Module_Setup() => Assert.Contains("calculator", ModuleSetupConstants.IconKeys);
}
