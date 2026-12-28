using HrmsLogin.Models;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class CareerPortalVisibilityTests
{
    private static readonly DateOnly Today = new(2026, 10, 19);

    [Fact]
    public void VisibilityMatrix_AllConditionsMet_IsPubliclyVisible()
    {
        var isVisible = RecruitmentRules.IsPubliclyVisible(
            isCompanyActive: true,
            isCompanyCareerEnabled: true,
            isVacancyActive: true,
            vacancyStatusCode: "OPEN",
            isArchived: false,
            openingDate: Today.AddDays(-5),
            closingDate: Today.AddDays(10),
            openings: 3,
            reservedOpenings: 1,
            requisitionStatusCode: "APPROVED",
            hasActiveCompanySitePosting: true,
            postingExpiryDate: Today.AddDays(10),
            today: Today,
            publicSlug: "senior-engineer-vac-01");

        Assert.True(isVisible);

        var (code, reason) = RecruitmentRules.GetPublicVisibilityStatus(
            isCompanyActive: true,
            isCompanyCareerEnabled: true,
            isVacancyActive: true,
            vacancyStatusCode: "OPEN",
            isArchived: false,
            openingDate: Today.AddDays(-5),
            closingDate: Today.AddDays(10),
            openings: 3,
            reservedOpenings: 1,
            requisitionStatusCode: "APPROVED",
            hasActiveCompanySitePosting: true,
            postingExpiryDate: Today.AddDays(10),
            today: Today,
            publicSlug: "senior-engineer-vac-01");

        Assert.Equal("PUBLIC", code);
        Assert.Contains("Public", reason);
    }

    [Theory]
    [InlineData("inactive_company")]
    [InlineData("career_disabled")]
    [InlineData("archived_vacancy")]
    [InlineData("inactive_vacancy")]
    [InlineData("draft_vacancy")]
    [InlineData("future_opening")]
    [InlineData("past_closing")]
    [InlineData("zero_openings")]
    [InlineData("openings_exhausted")]
    [InlineData("requisition_not_approved")]
    [InlineData("no_active_posting")]
    [InlineData("expired_posting")]
    [InlineData("missing_slug")]
    public void VisibilityMatrix_EachConditionFailingAlone_HidesTheJob(string failureCondition)
    {
        var isCompanyActive = failureCondition != "inactive_company";
        var isCompanyCareerEnabled = failureCondition != "career_disabled";
        var isArchived = failureCondition == "archived_vacancy";
        var isVacancyActive = failureCondition != "inactive_vacancy";
        var vacancyStatusCode = failureCondition == "draft_vacancy" ? "DRAFT" : "OPEN";
        var openingDate = failureCondition == "future_opening" ? Today.AddDays(1) : Today.AddDays(-5);
        var closingDate = failureCondition == "past_closing" ? Today.AddDays(-1) : Today.AddDays(10);
        var openings = failureCondition == "zero_openings" ? 0 : 3;
        var reservedOpenings = failureCondition == "openings_exhausted" ? 3 : 1;
        var requisitionStatusCode = failureCondition == "requisition_not_approved" ? "SUBMITTED" : "APPROVED";
        var hasActiveCompanySitePosting = failureCondition != "no_active_posting";
        var postingExpiryDate = failureCondition == "expired_posting" ? Today.AddDays(-1) : Today.AddDays(10);
        var publicSlug = failureCondition == "missing_slug" ? "" : "senior-engineer-vac-01";

        var isVisible = RecruitmentRules.IsPubliclyVisible(
            isCompanyActive,
            isCompanyCareerEnabled,
            isVacancyActive,
            vacancyStatusCode,
            isArchived,
            openingDate,
            closingDate,
            openings,
            reservedOpenings,
            requisitionStatusCode,
            hasActiveCompanySitePosting,
            postingExpiryDate,
            Today,
            publicSlug);

        Assert.False(isVisible, $"Job should be hidden when {failureCondition} fails.");

        var (code, _) = RecruitmentRules.GetPublicVisibilityStatus(
            isCompanyActive,
            isCompanyCareerEnabled,
            isVacancyActive,
            vacancyStatusCode,
            isArchived,
            openingDate,
            closingDate,
            openings,
            reservedOpenings,
            requisitionStatusCode,
            hasActiveCompanySitePosting,
            postingExpiryDate,
            Today,
            publicSlug);

        Assert.NotEqual("PUBLIC", code);
    }

    [Fact]
    public void WhitelistModel_WhenSalaryHidden_SuppressesSalaryValues()
    {
        var jobWithHiddenSalary = new PublicCareerJobView(
            CompanySlug: "hq",
            CompanyName: "HQ Holdings",
            CompanyLogoUrl: null,
            JobSlug: "test-job",
            Title: "Developer",
            Department: "Technology",
            BranchOrSite: "HQ",
            EmploymentType: "Full-Time",
            PublicSummary: "Great job",
            Description: "Full details",
            Requirements: "Degree",
            Benefits: "Healthcare",
            OpeningDate: Today,
            ClosingDate: Today.AddDays(30),
            Openings: 1,
            SalaryMinimum: null,
            SalaryMaximum: null,
            ShowSalary: false,
            AccentColour: "#0f766e",
            ContactEmail: "hr@company.com",
            PrivacyNoticeUrl: null,
            PostedDate: DateTimeOffset.UtcNow);

        Assert.False(jobWithHiddenSalary.ShowSalary);
        Assert.Null(jobWithHiddenSalary.SalaryMinimum);
        Assert.Null(jobWithHiddenSalary.SalaryMaximum);

        // Verify that internal sensitive property names are NOT on PublicCareerJobView
        var properties = typeof(PublicCareerJobView).GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain("RequisitionId", properties);
        Assert.DoesNotContain("Justification", properties);
        Assert.DoesNotContain("HeadcountReason", properties);
        Assert.DoesNotContain("HiringManagerId", properties);
        Assert.DoesNotContain("RecruiterUserId", properties);
        Assert.DoesNotContain("ApplicantCount", properties);
        Assert.DoesNotContain("OverrideReason", properties);
        Assert.DoesNotContain("VacancyId", properties);
    }

    [Fact]
    public void CareerSlugHelper_GeneratesCleanAsciiSlug()
    {
        var slug = CareerSlugHelper.GenerateJobSlug("Senior Software Engineer (Backend)", "VAC-ENG/2026-01");
        Assert.Equal("senior-software-engineer-backend-vac-eng-2026-01", slug);

        Assert.True(CareerSlugHelper.IsValidSlug(slug));
        Assert.False(CareerSlugHelper.IsValidSlug("Invalid/Slug!"));
        Assert.False(CareerSlugHelper.IsValidSlug(""));
        Assert.False(CareerSlugHelper.IsValidSlug(null));
    }

    [Theory]
    [InlineData("#0f766e", true)]
    [InlineData("#2563eb", true)]
    [InlineData("#fff", true)]
    [InlineData("#123456", true)]
    [InlineData("red", false)]
    [InlineData("#12345", false)]
    [InlineData("0f766e", false)]
    [InlineData("", false)]
    public void CareerSlugHelper_ValidatesHexColours(string hex, bool expected)
    {
        Assert.Equal(expected, CareerSlugHelper.IsValidHexColour(hex));
    }

    [Theory]
    [InlineData("https://www.example.com/logo.png", "hq", "https://www.example.com/logo.png")]
    [InlineData("/uploads/company-logos/acme.png", "hq", "/uploads/company-logos/acme.png")]
    [InlineData("/ProfileImages/0123456789abcdef0123456789abcdef", "hq", "/careers/hq/logo.png?v=0123456789abcdef0123456789abcdef")]
    [InlineData("/ProfileImages/0123456789abcdef0123456789abcdef", "", null)]
    [InlineData("/uploads/private/secret.png", "hq", null)]
    [InlineData("javascript:alert(1)", "hq", null)]
    [InlineData("", "hq", null)]
    [InlineData(null, "hq", null)]
    public void CareerPortalService_ResolvePublicLogoUrl_HandlesAllLogoSourcesSafely(
        string? rawLogoUrl,
        string? companySlug,
        string? expected)
    {
        Assert.Equal(expected, CareerPortalService.ResolvePublicLogoUrl(rawLogoUrl, companySlug));
    }
}
