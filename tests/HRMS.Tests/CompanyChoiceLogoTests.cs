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
}
