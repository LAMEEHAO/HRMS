using HrmsLogin.Models;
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
}
