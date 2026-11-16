using HrmsLogin.Services;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentStatusRegistryTests
{
    [Fact]
    public void AllRegisteredStatuses_HaveValidLabelsAndColourTokens()
    {
        var all = RecruitmentStatusRegistry.All;
        Assert.NotEmpty(all);

        foreach (var def in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(def.Code), "Status code must not be null or whitespace.");
            Assert.False(string.IsNullOrWhiteSpace(def.Label), $"Status {def.Code} must have a non-empty label.");
            Assert.False(string.IsNullOrWhiteSpace(def.Stage), $"Status {def.Code} must have an assigned stage.");
            Assert.True(Enum.IsDefined(typeof(StatusColour), def.Colour), $"Status {def.Code} must have a valid StatusColour.");

            var cssClass = RecruitmentStatusRegistry.ToCssClass(def.Colour);
            Assert.StartsWith("status-pill-", cssClass);
        }
    }

    [Theory]
    [InlineData("NEW")]
    [InlineData("INVITED")]
    [InlineData("SCREENING")]
    [InlineData("SHORTLISTED")]
    [InlineData("READY_FOR_INTERVIEW")]
    [InlineData("INTERVIEW")]
    [InlineData("OFFER")]
    [InlineData("HIRED")]
    [InlineData("ON_HOLD")]
    [InlineData("REJECTED")]
    [InlineData("WITHDRAWN")]
    [InlineData("NOT_INVITED")]
    [InlineData("FORM_INVITED")]
    [InlineData("DRAFT")]
    [InlineData("SUBMITTED")]
    [InlineData("REVIEWED")]
    [InlineData("EXPIRED")]
    [InlineData("OPEN")]
    [InlineData("CLOSED")]
    [InlineData("CANCELLED")]
    [InlineData("ACTIVE")]
    [InlineData("PENDING_HR_REVIEW")]
    [InlineData("PENDING_APPROVAL")]
    [InlineData("PENDING_MANAGEMENT")]
    [InlineData("RETURNED")]
    [InlineData("APPROVED")]
    [InlineData("FULFILLED")]
    [InlineData("SCHEDULED")]
    [InlineData("PENDING_SLOT_SELECTION")]
    [InlineData("IN_PROGRESS")]
    [InlineData("COMPLETED")]
    [InlineData("RESCHEDULED")]
    [InlineData("NO_SHOW")]
    [InlineData("OFFER_PREPARATION")]
    [InlineData("OFFER_PENDING_APPROVAL")]
    [InlineData("OFFER_APPROVED")]
    [InlineData("OFFER_EXTENDED")]
    [InlineData("OFFER_ACCEPTED")]
    [InlineData("SENT")]
    [InlineData("ACCEPTED")]
    [InlineData("CONVERTED")]
    [InlineData("OFFER_CONVERTED")]
    [InlineData("DECLINED")]
    [InlineData("RETURNED_FOR_REVISION")]
    [InlineData("NOT_STARTED")]
    [InlineData("PENDING")]
    [InlineData("SENDING")]
    [InlineData("DELIVERED")]
    [InlineData("FAILED")]
    [InlineData("STRONG_HIRE")]
    [InlineData("HIRE")]
    [InlineData("HOLD")]
    [InlineData("NO_HIRE")]
    [InlineData("STRONG_NO_HIRE")]
    [InlineData("FURTHER_INTERVIEW")]
    [InlineData("PUBLIC")]
    [InlineData("NOT_PUBLIC")]
    [InlineData("NOT_PUBLIC_DISABLED")]
    [InlineData("NOT_PUBLIC_NO_POSTING")]
    [InlineData("NOT_PUBLIC_NOT_OPEN")]
    [InlineData("NOT_PUBLIC_REQ_PENDING")]
    [InlineData("NOT_PUBLIC_CLOSED")]
    [InlineData("NOT_PUBLIC_FUTURE")]
    [InlineData("NOT_PUBLIC_NO_OPENINGS")]
    [InlineData("NOT_PUBLIC_ARCHIVED")]
    [InlineData("NOT_PUBLIC_NO_SLUG")]
    public void KnownRecruitmentStatusCodes_ResolveToValidDefinitions(string code)
    {
        var def = RecruitmentStatusRegistry.Resolve(code);
        Assert.NotNull(def);
        Assert.Equal(code, def.Code, ignoreCase: true);
        Assert.False(string.IsNullOrWhiteSpace(def.Label));
        Assert.NotEqual("Not provided", def.Label, StringComparer.OrdinalIgnoreCase);
        Assert.True(Enum.IsDefined(typeof(StatusColour), def.Colour));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NullOrEmptyStatusCode_ResolvesToVisibleNeutralUnknownPill(string? code)
    {
        var def = RecruitmentStatusRegistry.Resolve(code);
        Assert.NotNull(def);
        Assert.Equal("UNKNOWN", def.Code);
        Assert.Equal("Unknown", def.Label);
        Assert.Equal(StatusColour.Neutral, def.Colour);
        Assert.Equal("status-pill-neutral", RecruitmentStatusRegistry.ToCssClass(def.Colour));
    }

    [Fact]
    public void UnknownCustomCode_RendersVisibleNeutralPillWithRawCode()
    {
        var def = RecruitmentStatusRegistry.Resolve("CUSTOM_AUDIT_PENDING", stage: "Verification");
        Assert.NotNull(def);
        Assert.Equal("CUSTOM_AUDIT_PENDING", def.Code);
        Assert.Equal("CUSTOM AUDIT PENDING", def.Label);
        Assert.Equal("Verification", def.Stage);
        Assert.Equal(StatusColour.Neutral, def.Colour);
        Assert.Equal("status-pill-neutral", RecruitmentStatusRegistry.ToCssClass(def.Colour));
    }

    [Fact]
    public void DbOverrideLabel_TakesPrecedenceWhenProvided()
    {
        var def = RecruitmentStatusRegistry.Resolve("NEW", dbOverrideLabel: "Unprocessed Submission");
        Assert.NotNull(def);
        Assert.Equal("NEW", def.Code);
        Assert.Equal("Unprocessed Submission", def.Label);
        Assert.Equal(StatusColour.Info, def.Colour);
    }

    [Fact]
    public void RecruitmentNextStep_DerivesCandidateStagesCorrectly()
    {
        // 1. New application
        var next1 = RecruitmentNextStep.ForCandidate("NEW");
        Assert.Equal("Screening", next1.Stage);
        Assert.Contains("Review", next1.NextStep);

        // 2a. Shortlisted (unsent fill-up form)
        var nextShortlisted = RecruitmentNextStep.ForCandidate("SHORTLISTED");
        Assert.Equal("Shortlisted", nextShortlisted.Stage);
        Assert.Contains("Send pre-interview questionnaire", nextShortlisted.NextStep);

        // 2b. Pre-hire form pending
        var expiry = DateTimeOffset.UtcNow.AddDays(3);
        var next2 = RecruitmentNextStep.ForCandidate("SHORTLISTED", preHireFormStatus: "FORM_INVITED", fillUpExpiresAt: expiry);
        Assert.Equal("Pre-interview questionnaire", next2.Stage);
        Assert.Contains("pending", next2.NextStep);

        // 3. Interview with missing scorecards
        var next3 = RecruitmentNextStep.ForCandidate("INTERVIEW", interviewCount: 1, completedScorecards: 1, requiredScorecards: 2);
        Assert.Equal("Interviews", next3.Stage);
        Assert.Contains("1/2", next3.NextStep);

        // 4. Offer pending approval
        var next4 = RecruitmentNextStep.ForCandidate("OFFER", offerStatus: "PENDING_APPROVAL", offerStep: 1, offerTotalSteps: 2, offerApprover: "Finance Director");
        Assert.Equal("Offers", next4.Stage);
        Assert.Contains("Finance Director", next4.NextStep);

        // 5. Accepted offer ready for conversion
        var next5 = RecruitmentNextStep.ForCandidate("OFFER", offerStatus: "ACCEPTED",preHireFormSubmitted:true);
        Assert.Equal("Offers", next5.Stage);
        Assert.Contains("Convert to employee", next5.NextStep);

        // 6. Rejected
        var next6 = RecruitmentNextStep.ForCandidate("REJECTED");
        Assert.Equal("Archived", next6.Stage);
    }

    [Fact]
    public void RecruitmentNextStep_DerivesVacancyAndOfferStagesCorrectly()
    {
        var vacNext = RecruitmentNextStep.ForVacancy("REQ-042", 12, 2, "OPEN");
        Assert.Equal("Vacancies", vacNext.Stage);
        Assert.Contains("REQ-042", vacNext.NextStep);
        Assert.Contains("12 applicants", vacNext.NextStep);

        var offerNext = RecruitmentNextStep.ForOffer("PENDING_APPROVAL", 2, 3, "VP HR");
        Assert.Equal("Offers", offerNext.Stage);
        Assert.Contains("VP HR", offerNext.NextStep);
        Assert.Contains("Step 2 of 3", offerNext.NextStep);

        var convertedOffer = RecruitmentNextStep.ForOffer("ACCEPTED", 1, 1, null, isConverted: true);
        Assert.Equal("Offers", convertedOffer.Stage);
        Assert.Equal("Converted to employee", convertedOffer.NextStep);
    }

    [Fact]
    public void SentOfferStatus_ResolvesFromReferenceDataAndFallbackConsistently()
    {
        var code = RecruitmentOfferState.DisplayCode("SENT", ready: false, converted: false);
        Assert.Equal("SENT", code);

        var defaultPill = RecruitmentStatusRegistry.Resolve(code, "Offers");
        Assert.Equal("SENT", defaultPill.Code);
        Assert.Equal("Sent", defaultPill.Label);
        Assert.Equal(StatusColour.Info, defaultPill.Colour);

        var dbDrivenLabel = RecruitmentOfferState.DisplayLabel("SENT", code, "Sent");
        Assert.Equal("Sent", dbDrivenLabel);
        Assert.Equal("Sent", RecruitmentStatusRegistry.Resolve(code, "Offers", dbDrivenLabel).Label);

        var customDbLabel = RecruitmentOfferState.DisplayLabel("SENT", code, "Dispatched to Candidate");
        Assert.Equal("Dispatched to Candidate", RecruitmentStatusRegistry.Resolve(code, "Offers", customDbLabel).Label);

        // Raw code-seeded stubs fall back to registry label; synthesized workflow states keep specialized labels.
        Assert.Null(RecruitmentOfferState.DisplayLabel("SENT", code, "SENT"));
        Assert.Null(RecruitmentOfferState.DisplayLabel("DRAFT", "OFFER_PREPARATION", "Draft"));
        Assert.Null(RecruitmentOfferState.DisplayLabel("SENT", "CONVERTED", "Sent"));
    }
}
