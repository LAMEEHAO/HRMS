using HrmsLogin.Models;
using HrmsLogin.Services;
using SkiaSharp;
using Xunit;

namespace HRMS.Tests;

public sealed class EnameCardTests
{
    [Fact]
    public void CompanyCardThemes_ResolvesPaletteSafely()
    {
        var (dark, accent) = CompanyCardThemes.Resolve(0);
        Assert.Equal("#0f172a", dark);
        Assert.Equal("#ea580c", accent);
    }

    [Fact]
    public void BuildVCard_FormatsStandardVCard3Structure()
    {
        var vcard = EnameCardView.BuildVCard(
            fullName: "Mark Smith",
            jobTitle: "Project Manager",
            department: "IT Solutions",
            companyName: "HQ Holdings Sdn Bhd",
            email: "mark.smith@hqholdings.com",
            phone: "+60 12-345 6789",
            address: "Level 15, Menara HQ, Kuala Lumpur",
            website: "https://hqholdings.com");

        Assert.Contains("BEGIN:VCARD", vcard);
        Assert.Contains("VERSION:3.0", vcard);
        Assert.Contains("FN:Mark Smith", vcard);
        Assert.Contains("N:Smith;Mark;;;", vcard);
        Assert.Contains("ORG:HQ Holdings Sdn Bhd;IT Solutions", vcard);
        Assert.Contains("TITLE:Project Manager", vcard);
        Assert.Contains("TEL;TYPE=CELL,VOICE:+60 12-345 6789", vcard);
        Assert.Contains("EMAIL;TYPE=WORK,INTERNET:mark.smith@hqholdings.com", vcard);
        Assert.Contains("ADR;TYPE=WORK:;;Level 15, Menara HQ, Kuala Lumpur;;;;", vcard);
        Assert.Contains("URL:https://hqholdings.com", vcard);
        Assert.Contains("END:VCARD", vcard);
    }

    [Fact]
    public void BuildVCard_OmitsOptionalFieldsWhenEmpty()
    {
        var vcard = EnameCardView.BuildVCard(
            fullName: "SingleName",
            jobTitle: "Developer",
            department: "Engineering",
            companyName: "HQ Group",
            email: null,
            phone: "",
            address: "   ",
            website: null);

        Assert.Contains("BEGIN:VCARD", vcard);
        Assert.Contains("FN:SingleName", vcard);
        Assert.Contains("N:;SingleName;;;", vcard);
        Assert.DoesNotContain("TEL", vcard);
        Assert.DoesNotContain("EMAIL", vcard);
        Assert.DoesNotContain("ADR", vcard);
        Assert.DoesNotContain("URL", vcard);
        Assert.Contains("END:VCARD", vcard);
    }

    [Fact]
    public void EnameCardView_HoldsExpectedDataAndDefaultTheme()
    {
        var card = new EnameCardView(
            FullName: "Jane Doe",
            JobTitle: "Lead Architect",
            Department: "Technology",
            EmployeeNo: "EMP-001",
            CompanyName: "HQ Holdings",
            CompanyRegNo: "123456-X",
            CompanyLogoUrl: "/images/logo.png",
            CompanyWebsite: "https://example.com",
            WorkEmail: "jane@example.com",
            MobilePhone: "+6012345678",
            OfficeAddress: "Tower 1",
            ThemeDark: "#0f172a",
            ThemeAccent: "#ea580c",
            VCardText: "BEGIN:VCARD\nEND:VCARD",
            ThemeClass: "ename-theme-1");

        Assert.Equal("Jane Doe", card.FullName);
        Assert.Equal("Lead Architect", card.JobTitle);
        Assert.Equal("ename-theme-1", card.ThemeClass);
        Assert.Equal("#ea580c", card.ThemeAccent);
    }

    [Fact]
    public void BuildPngDataUrl_GeneratesValidCrispQrPngForFullAndUnicodeVCardAndNullForEmpty()
    {
        Assert.Null(EnameCardQrCode.BuildPngDataUrl(null));
        Assert.Null(EnameCardQrCode.BuildPngDataUrl("   "));

        var vcard = EnameCardView.BuildVCard(
            fullName: "Fu Kit 陈",
            jobTitle: "Chief Executive Officer",
            department: "Administration & Operations",
            companyName: "HQ Holdings Sdn Bhd",
            email: "fukit452@gmail.com",
            phone: "0112344366",
            address: "Level 15, Menara HQ, Kuala Lumpur, Malaysia",
            website: "https://www.i-ruma.com/");

        var dataUrl = EnameCardQrCode.BuildPngDataUrl(vcard);
        Assert.NotNull(dataUrl);
        Assert.StartsWith("data:image/png;base64,", dataUrl);

        var bytes = Convert.FromBase64String(dataUrl["data:image/png;base64,".Length..]);
        using var bitmap = SKBitmap.Decode(bytes);
        Assert.NotNull(bitmap);
        Assert.Equal(bitmap.Width, bitmap.Height);
        Assert.True(bitmap.Width >= 100);

        var hasDarkModule = false;
        var hasLightBackground = false;
        for (var y = 0; y < bitmap.Height && (!hasDarkModule || !hasLightBackground); y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Red == 15 && pixel.Green == 23 && pixel.Blue == 42) hasDarkModule = true;
                else if (pixel.Red == 255 && pixel.Green == 255 && pixel.Blue == 255) hasLightBackground = true;
            }
        }
        Assert.True(hasDarkModule);
        Assert.True(hasLightBackground);
    }
}
