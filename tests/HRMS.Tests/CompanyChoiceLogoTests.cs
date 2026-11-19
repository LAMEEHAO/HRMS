using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class CompanyLogoSourceTests
{
    [Theory]
    [InlineData("https://example.invalid/logo.png", "https://example.invalid/logo.png")]
    [InlineData(" http://example.invalid/logo.svg ", "http://example.invalid/logo.svg")]
    [InlineData("/uploads/company-logos/hq.png", "/uploads/company-logos/hq.png")]
    [InlineData(null, null)]
    [InlineData(" ", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("data:image/svg+xml,example", null)]
    [InlineData("//example.invalid/logo.png", null)]
    [InlineData("/uploads/company-logos/../private.png", null)]
    [InlineData("/uploads/company-logos/%2e%2e/private.png", null)]
    [InlineData("https://user:secret@example.invalid/logo.png", null)]
    [InlineData("https://example.invalid/\nlogo.png", null)]
    public void Only_supported_saved_image_sources_are_displayed(string? source, string? expected)
    {
        var choice = new CompanyChoice(1, "HQ", "Example", true, true) { LogoUrl = source };
        Assert.Equal(expected, choice.DisplayLogoUrl);
        Assert.DoesNotContain(CompanyClaims.Build(choice, true), x => x.Value == source && x.Type.Contains("logo"));
    }

    [Fact]
    public void SelectDefault_prefers_employee_home_company_before_hq_or_extra_grants()
    {
        var hq = new CompanyChoice(1, "HQ", "HQ Holdings Sdn Bhd", true, false);
        var extra = new CompanyChoice(2, "IR", "i-Ruma", true, false);
        var home = new CompanyChoice(3, "OI", "Original Intelligence Sdn Bhd", false, true);

        Assert.Equal(home.Id, CompanyContextService.SelectDefault([hq, extra, home])!.Id);
        Assert.Equal(home.Id, CompanyContextService.SelectDefault([home])!.Id);
        Assert.Equal(extra.Id, CompanyContextService.SelectDefault([hq with { IsDefault = false }, extra])!.Id);
        Assert.Equal(10, CompanyContextService.SelectDefault([new(10, "A", "Alpha", false, false), new(11, "B", "Beta", false, false)])!.Id);
        Assert.Null(CompanyContextService.SelectDefault([]));
    }
}
