using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentPublicValidationTests
{
    private static RecruitmentInput ValidInput() => new()
    {
        FullName = "Test Applicant", PersonalEmail = "applicant@example.test", MobileNo = "+60123456789",
        DataConsent = true, Address = "Current address", PermanentAddress = "Permanent address",
        AvailabilityDate = new DateOnly(2026, 12, 1), InformationDeclaration = true,
        EmergencyContacts = [new() { ContactName = "Test Contact", RelationshipId = 1, ContactNo = "+60123456780" }],
        PreInterview = new() { Motivation="Motivation",RelevantExperience="Experience",Achievement="Achievement",ProblemSolving="Problem",Teamwork="Teamwork",SkillsAndTools="Skills" }
    };

    [Fact]
    public void Unused_optional_rows_do_not_block_submission_with_hidden_binding_errors()
    {
        var input = ValidInput(); input.Education.Add(new()); input.Employment.Add(new()); input.References.Add(new());
        var state = new ModelStateDictionary();
        state.AddModelError("Input.Education[0].EducationLevelId", "The value '' is invalid.");
        state.AddModelError("Input.Employment[0].StartDate", "The value '' is invalid.");
        state.AddModelError("Input.References[0].Email", "Email is invalid.");
        RecruitmentPublicValidation.IgnoreUnusedRows(input, state);
        RecruitmentPublicValidation.ValidateSubmission(input, false, state);
        Assert.True(state.IsValid);
    }

    [Fact]
    public void Used_education_rows_keep_the_error_and_identify_the_missing_dropdown()
    {
        var input = ValidInput(); input.Education.Add(new() { Institution = "Test College" });
        var state = new ModelStateDictionary(); state.AddModelError("Input.Education[0].EducationLevelId", "The value '' is invalid.");
        RecruitmentPublicValidation.IgnoreUnusedRows(input, state);
        RecruitmentPublicValidation.ValidateSubmission(input, false, state);
        RecruitmentPublicValidation.NormalizeBindingErrors(state);
        Assert.False(state.IsValid);
        Assert.Equal("Choose a valid option.", Assert.Single(state["Input.Education[0].EducationLevelId"]!.Errors).ErrorMessage);
        Assert.Equal("Education entry 1 — Education level", RecruitmentPublicValidation.LabelFor("Input.Education[0].EducationLevelId"));
    }

    [Fact]
    public void Missing_application_contact_and_consent_have_separate_field_errors()
    {
        var state = new ModelStateDictionary(); RecruitmentPublicValidation.ValidateSubmission(new(), false, state);
        foreach (var key in new[] { "Input.FullName", "Input.PersonalEmail", "Input.MobileNo", "Input.DataConsent" })
            Assert.NotEmpty(state[key]!.Errors);
        Assert.False(state.ContainsKey(""));
    }

    [Fact]
    public void Fill_up_questionnaire_requires_its_own_answers_and_declaration()
    {
        var input = ValidInput(); input.Address = null; input.PermanentAddress = null; input.AvailabilityDate = null;
        input.InformationDeclaration = false; input.EmergencyContacts.Clear(); input.PreInterview = new();
        var state = new ModelStateDictionary(); RecruitmentPublicValidation.ValidateSubmission(input, true, state);
        foreach (var key in new[] { "Input.PreInterview.Motivation", "Input.PreInterview.RelevantExperience", "Input.InformationDeclaration" })
            Assert.NotEmpty(state[key]!.Errors);
        Assert.False(state.ContainsKey("Input.Address")); Assert.False(state.ContainsKey("Input.EmergencyContacts"));
    }

    [Fact]
    public void Questionnaire_does_not_revalidate_legacy_contact_fields()
    {
        var input = ValidInput(); input.EmergencyContacts.Add(new() { ContactName = "Other contact", ContactNo = "bad", Email = "not-an-email" });
        var state = new ModelStateDictionary(); RecruitmentPublicValidation.ValidateSubmission(input, true, state);
        Assert.True(state.IsValid);
    }

    [Fact]
    public void Old_emergency_drafts_are_preserved_without_blocking_the_new_questionnaire()
    {
        var input = ValidInput(); input.EmergencyContacts.Add(new() { ContactNo = "+60123456780" });
        var state = new ModelStateDictionary();
        RecruitmentPublicValidation.IgnoreUnusedRows(input, state);
        RecruitmentPublicValidation.ValidateSubmission(input, true, state);
        Assert.True(state.IsValid);
        Assert.Equal("+60123456780", input.EmergencyContacts[1].ContactNo);
    }

    [Fact]
    public void Background_rules_highlight_year_dates_salary_position_and_referee_consent()
    {
        var input = ValidInput();
        input.Education.Add(new() { Institution = "College", EducationLevelId = 1, StartYear = 1800, EndYear = 1700 });
        input.Employment.Add(new() { CompanyName = "Employer", LastSalary = -1, StartDate = new(2024, 1, 1), EndDate = new(2023, 1, 1) });
        input.References.Add(new() { RefereeName = "Referee" });
        var state = new ModelStateDictionary(); RecruitmentPublicValidation.ValidateSubmission(input, false, state);
        foreach (var key in new[] { "Input.Education[0].StartYear", "Input.Education[0].EndYear", "Input.Employment[0].Position", "Input.Employment[0].EndDate", "Input.Employment[0].LastSalary", "Input.References[0].ConsentObtained" })
            Assert.NotEmpty(state[key]!.Errors);
    }

    [Theory]
    [InlineData("Input.ExpectedSalary", "Enter a valid number.")]
    [InlineData("Input.AvailabilityDate", "Enter a valid date.")]
    [InlineData("Input.Education[3].EducationLevelId", "Choose a valid option.")]
    public void Binding_errors_are_replaced_without_echoing_the_submitted_value(string key, string expected)
    {
        var state = new ModelStateDictionary(); state.AddModelError(key, "The value 'private-value' is invalid.");
        RecruitmentPublicValidation.NormalizeBindingErrors(state);
        Assert.Equal(expected, Assert.Single(state[key]!.Errors).ErrorMessage);
    }

    [Fact]
    public void CV_errors_target_the_upload_field_but_expired_links_stay_general()
    {
        var state = new ModelStateDictionary(); RecruitmentPublicValidation.AddRuleError(state, "Upload your CV before submitting.");
        Assert.NotEmpty(state["Cv"]!.Errors);
        RecruitmentPublicValidation.AddRuleError(state, "This link is expired."); Assert.NotEmpty(state[""]!.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Complete_valid_forms_have_no_errors(bool fillUp)
    {
        var state = new ModelStateDictionary(); RecruitmentPublicValidation.ValidateSubmission(ValidInput(), fillUp, state);
        Assert.True(state.IsValid);
    }

    [Fact]
    public void Start_application_feedback_includes_unchecked_consent()
    {
        var state = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidateStart(new() { FullName = "Applicant", PersonalEmail = "test@example.test", MobileNo = "+60123456789" }, state);
        Assert.Equal("Input.DataConsent", Assert.Single(state).Key);
    }
}
