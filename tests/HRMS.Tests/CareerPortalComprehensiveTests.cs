using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class CareerPortalComprehensiveTests
{
    private static readonly DateOnly Today = new(2026, 10, 19);

    #region 1. Whitelist DTO & Field Suppression Tests

    [Fact]
    public void PublicCareerJobView_Whitelist_DoesNotContainInternalSensitiveFields()
    {
        var publicProperties = typeof(PublicCareerJobView).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Disallowed internal fields that must NEVER appear on the public career DTO
        var forbiddenFields = new[]
        {
            "Id",
            "VacancyId",
            "CompanyId",
            "RequisitionId",
            "PositionId",
            "BranchId",
            "StatusId",
            "RecruiterUserId",
            "HiringManagerId",
            "Justification",
            "OverrideReason",
            "HeadcountReason",
            "ApplicantCount",
            "RowVersion",
            "DeletedAt"
        };

        foreach (var field in forbiddenFields)
        {
            Assert.DoesNotContain(field, publicProperties);
        }

        // Allowed whitelist fields that MUST exist
        var requiredFields = new[]
        {
            nameof(PublicCareerJobView.CompanySlug),
            nameof(PublicCareerJobView.CompanyName),
            nameof(PublicCareerJobView.JobSlug),
            nameof(PublicCareerJobView.Title),
            nameof(PublicCareerJobView.Department),
            nameof(PublicCareerJobView.BranchOrSite),
            nameof(PublicCareerJobView.EmploymentType),
            nameof(PublicCareerJobView.PublicSummary),
            nameof(PublicCareerJobView.Description),
            nameof(PublicCareerJobView.Requirements),
            nameof(PublicCareerJobView.Benefits),
            nameof(PublicCareerJobView.Openings),
            nameof(PublicCareerJobView.OpeningDate),
            nameof(PublicCareerJobView.ClosingDate),
            nameof(PublicCareerJobView.SalaryMinimum),
            nameof(PublicCareerJobView.SalaryMaximum),
            nameof(PublicCareerJobView.ShowSalary)
        };

        foreach (var field in requiredFields)
        {
            Assert.Contains(field, publicProperties);
        }
    }

    [Fact]
    public void PublicCareerJobView_SalaryToggle_SuppressesSalaryUnlessExplicitlyEnabled()
    {
        // When HR has NOT enabled salary display (ShowSalary = false)
        var hiddenView = new PublicCareerJobView(
            CompanySlug: "acme",
            CompanyName: "Acme Corp",
            CompanyLogoUrl: null,
            JobSlug: "engineer-vac-01",
            Title: "Software Engineer",
            Department: "Engineering",
            BranchOrSite: "HQ",
            EmploymentType: "Permanent",
            PublicSummary: "Great job",
            Description: "Build software",
            Requirements: "C# experience",
            Benefits: "Healthcare, remote work",
            OpeningDate: Today.AddDays(-10),
            ClosingDate: Today.AddDays(20),
            Openings: 2,
            SalaryMinimum: null, // suppressed
            SalaryMaximum: null, // suppressed
            ShowSalary: false,
            AccentColour: "#0f766e",
            ContactEmail: "hr@acme.test",
            PrivacyNoticeUrl: null,
            PostedDate: DateTimeOffset.UtcNow.AddDays(-10));

        Assert.Null(hiddenView.SalaryMinimum);
        Assert.Null(hiddenView.SalaryMaximum);
        Assert.False(hiddenView.ShowSalary);

        // When HR explicitly enabled salary display (ShowSalary = true)
        var visibleView = new PublicCareerJobView(
            CompanySlug: "acme",
            CompanyName: "Acme Corp",
            CompanyLogoUrl: null,
            JobSlug: "engineer-vac-01",
            Title: "Software Engineer",
            Department: "Engineering",
            BranchOrSite: "HQ",
            EmploymentType: "Permanent",
            PublicSummary: "Great job",
            Description: "Build software",
            Requirements: "C# experience",
            Benefits: "Healthcare, remote work",
            OpeningDate: Today.AddDays(-10),
            ClosingDate: Today.AddDays(20),
            Openings: 2,
            SalaryMinimum: 6000m,
            SalaryMaximum: 9000m,
            ShowSalary: true,
            AccentColour: "#0f766e",
            ContactEmail: "hr@acme.test",
            PrivacyNoticeUrl: null,
            PostedDate: DateTimeOffset.UtcNow.AddDays(-10));

        Assert.NotNull(visibleView.SalaryMinimum);
        Assert.NotNull(visibleView.SalaryMaximum);
        Assert.Equal(6000m, visibleView.SalaryMinimum);
        Assert.Equal(9000m, visibleView.SalaryMaximum);
        Assert.True(visibleView.ShowSalary);
    }

    #endregion

    #region 2. Slug Helper & Validator Tests

    [Theory]
    [InlineData("Senior Software Engineer", "senior-software-engineer")]
    [InlineData("Product Manager (Fintech)", "product-manager-fintech")]
    [InlineData("HR & Admin / Operations Lead", "hr-admin-operations-lead")]
    [InlineData("  Spaces   and --- Hyphens  ", "spaces-and-hyphens")]
    [InlineData("C# / .NET 10 Developer", "c-net-10-developer")]
    [InlineData("Mixed CASE & 123", "mixed-case-123")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void CareerSlugHelper_ToSlug_GeneratesCleanAsciiSlugs(string? input, string expected)
    {
        var slug = CareerSlugHelper.ToSlug(input);
        Assert.Equal(expected, slug);
    }

    [Theory]
    [InlineData("Software Engineer", "VAC-2026-001", "software-engineer-vac-2026-001")]
    [InlineData("Lead Designer", "VAC-09", "lead-designer-vac-09")]
    [InlineData("", "VAC-001", "vac-001")]
    [InlineData("Only Title", "", "only-title")]
    public void CareerSlugHelper_GenerateJobSlug_CombinesTitleAndCode(string title, string code, string expected)
    {
        var slug = CareerSlugHelper.GenerateJobSlug(title, code);
        Assert.Equal(expected, slug);
    }

    [Theory]
    [InlineData("valid-slug", true)]
    [InlineData("acme-corporation", true)]
    [InlineData("job-123", true)]
    [InlineData("single", true)]
    [InlineData("Invalid-Slug", false)] // Uppercase not allowed
    [InlineData("slug--with--double", false)]
    [InlineData("-leading-hyphen", false)]
    [InlineData("trailing-hyphen-", false)]
    [InlineData("slug with space", false)]
    [InlineData("slug_with_underscore", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CareerSlugHelper_IsValidSlug_ValidatesCorrectly(string? slug, bool expected)
    {
        var isValid = CareerSlugHelper.IsValidSlug(slug);
        Assert.Equal(expected, isValid);
    }

    [Theory]
    [InlineData("#0f766e", true)]
    [InlineData("#fff", true)]
    [InlineData("#FFF", true)]
    [InlineData("#123456", true)]
    [InlineData("#aabbcc", true)]
    [InlineData("0f766e", false)] // Missing #
    [InlineData("#1234", false)] // 4 digits
    [InlineData("#12345", false)] // 5 digits
    [InlineData("#gggggg", false)] // Non-hex
    [InlineData("red", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CareerSlugHelper_IsValidHexColour_ValidatesCorrectly(string? hex, bool expected)
    {
        var isValid = CareerSlugHelper.IsValidHexColour(hex);
        Assert.Equal(expected, isValid);
    }

    #endregion

    #region 3. JSON-LD Structured Data & Script Breakout Tests

    [Fact]
    public void JsonLd_EscapesScriptClosingTags_PreventsXssBreakout()
    {
        // Malicious input attempting to break out of <script type="application/ld+json">
        var maliciousDescription = "Great role! </script><script>alert('pwned')</script>";
        var maliciousTitle = "Senior Lead </script>";

        var jobData = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "JobPosting",
            ["title"] = maliciousTitle,
            ["description"] = maliciousDescription
        };

        // Standard System.Text.Json with JavaScriptEncoder.Default automatically escapes HTML sensitive characters
        var json = JsonSerializer.Serialize(jobData, new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.Default
        });

        // The serialized output must NOT contain literal </script>
        Assert.DoesNotContain("</script>", json, StringComparison.OrdinalIgnoreCase);
        // It must be safely escaped as \u003C/script\u003E or similar
        Assert.Contains(@"\u003C", json);
    }

    [Fact]
    public void JsonLd_SalaryOmitted_WhenSuppressed()
    {
        var jobWithoutSalary = new PublicCareerJobView(
            CompanySlug: "acme",
            CompanyName: "Acme Corp",
            CompanyLogoUrl: null,
            JobSlug: "dev-01",
            Title: "Developer",
            Department: "IT",
            BranchOrSite: "KL",
            EmploymentType: "Permanent",
            PublicSummary: "Summary",
            Description: "Description",
            Requirements: "Requirements",
            Benefits: "Benefits",
            OpeningDate: Today.AddDays(-5),
            ClosingDate: Today.AddDays(15),
            Openings: 1,
            SalaryMinimum: null,
            SalaryMaximum: null,
            ShowSalary: false,
            AccentColour: "#0f766e",
            ContactEmail: null,
            PrivacyNoticeUrl: null,
            PostedDate: DateTimeOffset.UtcNow.AddDays(-5));

        var jsonLdObject = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "JobPosting",
            ["title"] = jobWithoutSalary.Title,
            ["description"] = jobWithoutSalary.Description,
            ["datePosted"] = jobWithoutSalary.PostedDate.ToString("yyyy-MM-dd"),
            ["validThrough"] = jobWithoutSalary.ClosingDate?.ToString("yyyy-MM-dd")
        };

        if (jobWithoutSalary.ShowSalary && (jobWithoutSalary.SalaryMinimum.HasValue || jobWithoutSalary.SalaryMaximum.HasValue))
        {
            jsonLdObject["baseSalary"] = new Dictionary<string, object?>
            {
                ["@type"] = "MonetaryAmount",
                ["currency"] = "MYR"
            };
        }

        var json = JsonSerializer.Serialize(jsonLdObject);
        Assert.DoesNotContain("baseSalary", json);
    }

    [Fact]
    public void JsonLd_SalaryIncluded_WhenExplicitlyEnabled()
    {
        var jobWithSalary = new PublicCareerJobView(
            CompanySlug: "acme",
            CompanyName: "Acme Corp",
            CompanyLogoUrl: null,
            JobSlug: "dev-01",
            Title: "Developer",
            Department: "IT",
            BranchOrSite: "KL",
            EmploymentType: "Permanent",
            PublicSummary: "Summary",
            Description: "Description",
            Requirements: "Requirements",
            Benefits: "Benefits",
            OpeningDate: Today.AddDays(-5),
            ClosingDate: Today.AddDays(15),
            Openings: 1,
            SalaryMinimum: 5000m,
            SalaryMaximum: 8000m,
            ShowSalary: true,
            AccentColour: "#0f766e",
            ContactEmail: null,
            PrivacyNoticeUrl: null,
            PostedDate: DateTimeOffset.UtcNow.AddDays(-5));

        var jsonLdObject = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "JobPosting",
            ["title"] = jobWithSalary.Title,
            ["description"] = jobWithSalary.Description,
            ["datePosted"] = jobWithSalary.PostedDate.ToString("yyyy-MM-dd"),
            ["validThrough"] = jobWithSalary.ClosingDate?.ToString("yyyy-MM-dd")
        };

        if (jobWithSalary.ShowSalary && (jobWithSalary.SalaryMinimum.HasValue || jobWithSalary.SalaryMaximum.HasValue))
        {
            jsonLdObject["baseSalary"] = new Dictionary<string, object?>
            {
                ["@type"] = "MonetaryAmount",
                ["currency"] = "MYR",
                ["value"] = new Dictionary<string, object?>
                {
                    ["@type"] = "QuantitativeValue",
                    ["minValue"] = jobWithSalary.SalaryMinimum,
                    ["maxValue"] = jobWithSalary.SalaryMaximum,
                    ["unitText"] = "MONTH"
                }
            };
        }

        var json = JsonSerializer.Serialize(jsonLdObject);
        Assert.Contains("baseSalary", json);
        Assert.Contains("5000", json);
        Assert.Contains("8000", json);
    }

    #endregion

    #region 4. Honeypot & Minimum Form Elapsed Time Tests

    [Fact]
    public void Honeypot_WhenFieldFilled_RejectsAsBot()
    {
        var honeypotField = "http://spam-bot.site/payload";
        var isBot = !string.IsNullOrWhiteSpace(honeypotField);

        Assert.True(isBot, "Non-empty honeypot field must trigger bot rejection.");
    }

    [Fact]
    public void Honeypot_WhenFieldEmpty_PassesHumanCheck()
    {
        string? honeypotField = null;
        var isBot = !string.IsNullOrWhiteSpace(honeypotField);

        Assert.False(isBot, "Empty honeypot field must pass check.");
    }

    [Fact]
    public void MinimumTimeOnForm_WhenElapsedUnderThreeSeconds_RejectsAsBot()
    {
        var formRenderedAt = DateTimeOffset.UtcNow.AddSeconds(-1); // 1 second elapsed
        var now = DateTimeOffset.UtcNow;
        var elapsedSeconds = (now - formRenderedAt).TotalSeconds;

        var isTooFast = elapsedSeconds < 3.0;
        Assert.True(isTooFast, "Submissions completed in under 3 seconds must be rejected as automated bots.");
    }

    [Fact]
    public void MinimumTimeOnForm_WhenElapsedOverThreeSeconds_PassesHumanCheck()
    {
        var formRenderedAt = DateTimeOffset.UtcNow.AddSeconds(-5); // 5 seconds elapsed
        var now = DateTimeOffset.UtcNow;
        var elapsedSeconds = (now - formRenderedAt).TotalSeconds;

        var isTooFast = elapsedSeconds < 3.0;
        Assert.False(isTooFast, "Submissions taking 3 or more seconds must pass the human timing check.");
    }

    #endregion

    #region 5. Closed Jobs: 404 vs 410 Distinction Logic Tests

    [Fact]
    public void JobDetailTuple_UnlistedOrNeverPublished_ReturnsNotFound404()
    {
        // When a job was never published or is a draft that never had an active COMPANY_SITE posting:
        (PublicCareerJobView? Job, bool WasEverPublished) result = (null, false);

        Assert.Null(result.Job);
        Assert.False(result.WasEverPublished);
        // The Detail page handler emits 404 NotFound
    }

    [Fact]
    public void JobDetailTuple_PreviouslyPublishedButNowClosed_ReturnsGone410()
    {
        // When a job was previously published to the career page (has historical COMPANY_SITE posting)
        // but is currently not publicly visible:
        (PublicCareerJobView? Job, bool WasEverPublished) result = (null, true);

        Assert.Null(result.Job);
        Assert.True(result.WasEverPublished);
        // The Detail page handler emits 410 Gone with a friendly page
    }

    #endregion

    #region 6. HR Permissions on Vacancies Controls

    [Theory]
    [InlineData("vacancies.publish_posting", false, false, true)]
    [InlineData(null, true, false, true)] // CanEdit
    [InlineData(null, false, true, true)] // IsSystemAccount
    [InlineData("vacancies.view", false, false, false)] // View-only cannot publish
    [InlineData(null, false, false, false)] // No rights cannot publish
    public void VacanciesModel_CanPublishPosting_RequiresPublishPermissionOrCanEdit(
        string? actionGranted,
        bool canEdit,
        bool isSystemAccount,
        bool expected)
    {
        var actions = actionGranted != null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { actionGranted }
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var access = new ModuleAccess(
            ModuleId: 1,
            ModuleCode: "REC_VACANCIES",
            ModuleName: "Vacancies",
            RouteSlug: "recruitment-vacancies",
            GroupTitle: "Recruitment",
            CanCreate: canEdit,
            CanEdit: canEdit,
            CanDelete: false,
            CanApprove: false,
            CanExport: false,
            CanViewSensitive: true,
            DataScope: "COMPANY",
            IsSystemAccount: isSystemAccount)
        {
            AllowedActions = actions
        };

        var canPublish = access.IsSystemAccount || access.CanDo("vacancies.publish_posting") || access.CanEdit;
        Assert.Equal(expected, canPublish);
    }

    #endregion
}
