using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentRedesignTests
{
    [Fact]
    public void StatusRegistry_ResolvesAllKnownStatuses_WithNonEmptyLabelAndColour()
    {
        var knownStatuses = new[]
        {
            "NEW", "INVITED", "SCREENING", "SHORTLISTED", "READY_FOR_INTERVIEW",
            "INTERVIEW", "OFFER", "HIRED", "ON_HOLD", "REJECTED", "WITHDRAWN",
            "NOT_INVITED", "FORM_INVITED", "DRAFT", "SUBMITTED", "REVIEWED", "EXPIRED",
            "OPEN", "CLOSED", "CANCELLED", "ACTIVE",
            "PENDING_HR_REVIEW", "PENDING_APPROVAL", "PENDING_MANAGEMENT", "RETURNED", "APPROVED", "FULFILLED",
            "SCHEDULED", "PENDING_SLOT_SELECTION", "IN_PROGRESS", "COMPLETED", "RESCHEDULED", "NO_SHOW",
            "SENT", "ACCEPTED", "DECLINED", "RETURNED_FOR_REVISION",
            "NOT_STARTED", "PENDING",
            "SENDING", "DELIVERED", "FAILED",
            "STRONG_HIRE", "HIRE", "HOLD", "NO_HIRE", "STRONG_NO_HIRE", "FURTHER_INTERVIEW"
        };

        foreach (var code in knownStatuses)
        {
            var def = RecruitmentStatusRegistry.Resolve(code);
            Assert.False(string.IsNullOrWhiteSpace(def.Code), $"Status {code} has blank code");
            Assert.False(string.IsNullOrWhiteSpace(def.Label), $"Status {code} has blank label");
            Assert.NotEqual("Not provided", def.Label, StringComparer.OrdinalIgnoreCase);
            var css = RecruitmentStatusRegistry.ToCssClass(def.Colour);
            Assert.StartsWith("status-pill-", css);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void StatusRegistry_NullOrWhitespace_ResolvesToNeutralUnknown_NeverNotProvided(string? code)
    {
        var def = RecruitmentStatusRegistry.Resolve(code, "Candidates");
        Assert.Equal("UNKNOWN", def.Code);
        Assert.Equal("Unknown", def.Label);
        Assert.NotEqual("Not provided", def.Label, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(StatusColour.Neutral, def.Colour);
        Assert.Equal("status-pill-neutral", RecruitmentStatusRegistry.ToCssClass(def.Colour));
    }

    [Fact]
    public void StatusRegistry_CustomOrUnknownCode_ResolvesToNeutralPillWithRawCode()
    {
        var def = RecruitmentStatusRegistry.Resolve("CUSTOM_PIPELINE_STATE", "CustomStage");
        Assert.Equal("CUSTOM_PIPELINE_STATE", def.Code);
        Assert.Equal("CUSTOM PIPELINE STATE", def.Label);
        Assert.Equal(StatusColour.Neutral, def.Colour);
        Assert.Equal("status-pill-neutral", RecruitmentStatusRegistry.ToCssClass(def.Colour));
    }

    [Fact]
    public void LegacySlugs_And_StageSlugs_AreCorrectlyCategorized()
    {
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-overview"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("my-interviews"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-requisitions"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-vacancies"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-candidates"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-interviews"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-offers"));
        Assert.False(RecruitmentModuleSlugs.IsStageSlug("recruitment-onboarding"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-setup"));

        Assert.True(RecruitmentModuleSlugs.IsLegacySlug("recruitment-management"));
        Assert.True(RecruitmentModuleSlugs.IsLegacySlug("recruitment-tools"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("form-fields-setup"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("requisition-approval-setup"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("offer-letter-templates"));
        Assert.True(RecruitmentModuleSlugs.IsStageSlug("recruitment-user-groups-setup"));
        Assert.True(RecruitmentModuleSlugs.IsLegacySlug("job-vacancies"));
        Assert.True(RecruitmentModuleSlugs.IsLegacySlug("candidates-applicants"));
    }

    [Theory]
    [InlineData("my-interviews", null, "/Dashboard/MyInterviews")]
    [InlineData("recruitment-management", null, "/Dashboard/RecruitmentOverview")]
    [InlineData("recruitment-tools", null, "/Dashboard/RecruitmentVacancies")]
    [InlineData("form-fields-setup", null, "/Dashboard/FormFieldsSetup")]
    [InlineData("requisition-approval-setup", null, "/Dashboard/RequisitionApprovalSetup")]
    [InlineData("offer-letter-templates", null, "/Dashboard/OfferLetterTemplates")]
    [InlineData("recruitment-user-groups-setup", null, "/Dashboard/RecruitmentUserGroupsSetup")]
    [InlineData("interview-templates-setup", null, "/Dashboard/InterviewTemplatesSetup")]
    [InlineData("recruitment-management", "requisitions", "/Dashboard/RecruitmentRequisitions")]
    [InlineData("recruitment-management", "job-vacancies", "/Dashboard/RecruitmentVacancies")]
    [InlineData("recruitment-management", "candidates-applicants", "/Dashboard/RecruitmentCandidates")]
    [InlineData("recruitment-management", "employee-fill-up-forms", "/Dashboard/RecruitmentCandidates")]
    [InlineData("recruitment-management", "interviews", "/Dashboard/RecruitmentInterviews")]
    [InlineData("recruitment-management", "job-offers", "/Dashboard/RecruitmentOffers")]
    [InlineData("recruitment-management", "recruitment-records", "/Dashboard/RecruitmentCandidates")]
    [InlineData("recruitment-tools", "job-postings", "/Dashboard/RecruitmentVacancies")]
    [InlineData("recruitment-tools", "invitations", "/Dashboard/RecruitmentVacancies")]
    [InlineData("recruitment-tools", "interview-templates", "/Dashboard/InterviewTemplatesSetup")]
    [InlineData("recruitment-tools", "email-delivery", "/Dashboard/RecruitmentEmailDelivery")]
    public void TryResolveRedirect_ResolvesAllLegacyBookmarks_ToNewDedicatedPages(string slug, string? section, string expectedPage)
    {
        var resolved = RecruitmentModuleSlugs.TryResolveRedirect(slug, section, out var targetPage, out _);
        Assert.True(resolved, $"Failed to resolve {slug} (section: {section})");
        Assert.Equal(expectedPage, targetPage);
    }

    [Fact]
    public void ModuleAccess_CanDo_GrantsAllActionsToSystemAccounts()
    {
        var access = new ModuleAccess(
            ModuleId: 1,
            ModuleCode: "RECRUITMENT_OFFERS",
            ModuleName: "Job Offers",
            RouteSlug: "recruitment-offers",
            GroupTitle: "Recruitment",
            CanCreate: false,
            CanEdit: false,
            CanDelete: false,
            CanApprove: false,
            CanExport: false,
            CanViewSensitive: false,
            DataScope: "COMPANY",
            IsSystemAccount: true);

        Assert.True(access.CanDo("offers.convert_to_employee"));
        Assert.True(access.CanDo("offers.prepare"));
        Assert.True(access.CanDo("offers.send"));
        Assert.True(access.CanDo("candidates.record_decision"));
    }

    [Fact]
    public void ModuleAccess_CanDo_RespectsAllowedActionsForNormalUsers()
    {
        var access = new ModuleAccess(
            ModuleId: 2,
            ModuleCode: "RECRUITMENT_CANDIDATES",
            ModuleName: "Candidates",
            RouteSlug: "recruitment-candidates",
            GroupTitle: "Recruitment",
            CanCreate: true,
            CanEdit: true,
            CanDelete: false,
            CanApprove: false,
            CanExport: false,
            CanViewSensitive: true,
            DataScope: "COMPANY",
            IsSystemAccount: false)
        {
            AllowedActions = new HashSet<string>(["candidates.record_decision", "candidates.view_sensitive_contact"], StringComparer.OrdinalIgnoreCase)
        };

        Assert.True(access.CanDo("candidates.record_decision"));
        Assert.True(access.CanDo("candidates.view_sensitive_contact"));
        Assert.False(access.CanDo("candidates.archive"));
        Assert.False(access.CanDo("offers.convert_to_employee"));
    }

    [Fact]
    public void ConvertToEmployeeGuard_FailsWithoutEmployeeListCreateAndViewSensitive()
    {
        // 1. User has offers.convert_to_employee, but no employee-list access at all
        ModuleAccess? empListAccess = null;
        var offersAccess = new ModuleAccess(3, "OFFERS", "Offers", "recruitment-offers", "Recruitment",
            CanCreate: true, CanEdit: true, CanDelete: false, CanApprove: true, CanExport: false, CanViewSensitive: true)
        {
            AllowedActions = new HashSet<string>(["offers.convert_to_employee"], StringComparer.OrdinalIgnoreCase)
        };

        var canConvertWithoutEmpList = offersAccess.IsSystemAccount || (offersAccess.CanDo("offers.convert_to_employee")
            && empListAccess != null && empListAccess.CanCreate && empListAccess.CanViewSensitive);
        Assert.False(canConvertWithoutEmpList);

        // 2. User has employee-list Create, but NOT View sensitive
        empListAccess = new ModuleAccess(4, "EMPLOYEE_LIST", "Employees", "employee-list", "Employees",
            CanCreate: true, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: false);

        var canConvertWithoutViewSensitive = offersAccess.IsSystemAccount || (offersAccess.CanDo("offers.convert_to_employee")
            && empListAccess != null && empListAccess.CanCreate && empListAccess.CanViewSensitive);
        Assert.False(canConvertWithoutViewSensitive);

        // 3. User has employee-list View sensitive, but NOT Create
        empListAccess = new ModuleAccess(4, "EMPLOYEE_LIST", "Employees", "employee-list", "Employees",
            CanCreate: false, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: true);

        var canConvertWithoutCreate = offersAccess.IsSystemAccount || (offersAccess.CanDo("offers.convert_to_employee")
            && empListAccess != null && empListAccess.CanCreate && empListAccess.CanViewSensitive);
        Assert.False(canConvertWithoutCreate);

        // 4. User has BOTH Create and View sensitive on employee-list AND offers.convert_to_employee
        empListAccess = new ModuleAccess(4, "EMPLOYEE_LIST", "Employees", "employee-list", "Employees",
            CanCreate: true, CanEdit: false, CanDelete: false, CanApprove: false, CanExport: false, CanViewSensitive: true);

        var canConvertFullyGuarded = offersAccess.IsSystemAccount || (offersAccess.CanDo("offers.convert_to_employee")
            && empListAccess != null && empListAccess.CanCreate && empListAccess.CanViewSensitive);
        Assert.True(canConvertFullyGuarded);
    }

    [Fact]
    public void NextStep_DerivesCorrectStageAndNextStep()
    {
        // Candidate: Screening
        var candScreening = RecruitmentNextStep.ForCandidate("NEW");
        Assert.Equal("Screening", candScreening.Stage);
        Assert.Contains("Review", candScreening.NextStep);

        // Candidate: Pre-interview questionnaire pending
        var expiry = DateTimeOffset.UtcNow.AddDays(3);
        var candForm = RecruitmentNextStep.ForCandidate("SHORTLISTED", "FORM_INVITED", expiry);
        Assert.Equal("Pre-interview questionnaire", candForm.Stage);
        Assert.Contains("remaining", candForm.NextStep);

        // Candidate: Interview in progress
        var candInterview = RecruitmentNextStep.ForCandidate("INTERVIEW", interviewCount: 2, completedScorecards: 1, requiredScorecards: 2);
        Assert.Equal("Interviews", candInterview.Stage);
        Assert.Contains("1/2", candInterview.NextStep);

        // Candidate: Offer accepted
        var candOffer = RecruitmentNextStep.ForCandidate("INTERVIEW", offerStatus: "ACCEPTED",preHireFormSubmitted:true);
        Assert.Equal("Offers", candOffer.Stage);
        Assert.Contains("Convert to employee", candOffer.NextStep);

        // Vacancy: Active postings
        var vac = RecruitmentNextStep.ForVacancy("REQ-001", applicantCount: 5, activePostingsCount: 2, vacancyStatus: "OPEN");
        Assert.Equal("Vacancies", vac.Stage);
        Assert.Contains("REQ-001", vac.NextStep);
        Assert.Contains("5 applicants", vac.NextStep);
        Assert.Contains("2 active postings", vac.NextStep);

        // Offer: Pending approval
        var off = RecruitmentNextStep.ForOffer("PENDING_APPROVAL", approvalStep: 1, approvalTotalSteps: 2, approverName: "HR Manager");
        Assert.Equal("Offers", off.Stage);
        Assert.Contains("Step 1 of 2", off.NextStep);
        Assert.Contains("HR Manager", off.NextStep);

        // Requisition: Pending HR review
        var req = RecruitmentNextStep.ForRequisition("PENDING_HR_REVIEW", hrReviewer: "hr.lead@example.com", approvalStep: 1, approvalTotalSteps: 1, approverName: null);
        Assert.Equal("Requisitions", req.Stage);
        Assert.Contains("hr.lead@example.com", req.NextStep);

        // Interview: Awaiting hiring decision vs decision recorded
        var pendingDecision = RecruitmentNextStep.ForInterview(1, DateTime.UtcNow.AddHours(-1), null, "COMPLETED", completedScorecards: 1, totalScorecards: 1, decisionRecorded: false);
        Assert.Equal("Interviews", pendingDecision.Stage);
        Assert.Contains("Awaiting hiring decision", pendingDecision.NextStep);

        var decided = RecruitmentNextStep.ForInterview(1, DateTime.UtcNow.AddHours(-1), null, "COMPLETED", completedScorecards: 1, totalScorecards: 1, decisionRecorded: true, decisionOutcome: "Offer");
        Assert.Equal("Interviews", decided.Stage);
        Assert.Contains("Decision: Offer", decided.NextStep);

        var pendingDecisionStatus = RecruitmentStatusRegistry.Resolve("PENDING_DECISION", "Interviews");
        Assert.Equal("Pending Decision", pendingDecisionStatus.Label);
        Assert.Equal(StatusColour.Warning, pendingDecisionStatus.Colour);
    }
}
