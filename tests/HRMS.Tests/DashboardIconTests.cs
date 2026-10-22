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
    public void Payroll_has_a_distinct_default_without_replacing_other_module_or_custom_icons(string module, string? saved, string expected)
        => Assert.Equal(expected, DashboardIconCatalog.ForModule(module, saved));

    [Fact]
    public void Calculator_is_available_in_Module_Setup() => Assert.Contains("calculator", ModuleSetupConstants.IconKeys);
}
