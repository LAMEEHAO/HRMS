using HrmsLogin.Services;
using System.Text.Json;
using Xunit;
namespace HRMS.Tests;
public sealed class PreInterviewQuestionnaireTests
{
    public static PreInterviewInput Answers() => new() { Motivation="Interested in the role",RelevantExperience="Relevant project",Achievement="Delivered a result",ProblemSolving="Investigated and resolved a problem",Teamwork="Collaborated on a project",SkillsAndTools="Used relevant tools" };
    [Fact] public void Drafts_can_be_incomplete_but_submissions_require_six_answers_and_confirmation()
    {
        Assert.Empty(PreInterviewQuestionnaire.Errors(new(), false));
        Assert.Equal(7, PreInterviewQuestionnaire.Errors(new(), true).Count);
        Assert.Empty(PreInterviewQuestionnaire.Errors(new(){PreInterview=Answers(),InformationDeclaration=true}, true));
    }
    [Fact] public void Original_application_fields_are_not_required_again()
    {
        var input=new RecruitmentInput{PreInterview=Answers(),InformationDeclaration=true};
        Assert.Empty(PreInterviewQuestionnaire.Errors(input,true));
        Assert.Equal(100,PreInterviewQuestionnaire.Progress(input));
    }
    [Fact] public void Text_limits_and_portfolio_schemes_are_checked_even_for_drafts()
    {
        var input=new RecruitmentInput{PreInterview=Answers()};input.PreInterview.Motivation=new string('a',1501);input.PreInterview.PortfolioUrl="javascript:alert(1)";
        var errors=PreInterviewQuestionnaire.Errors(input,false);
        Assert.Contains("Input.PreInterview.Motivation",errors.Keys);Assert.Contains("Input.PreInterview.PortfolioUrl",errors.Keys);
    }
    [Fact] public void Progress_tracks_answers_not_existing_contact_or_CV_data()
    {
        var input=new RecruitmentInput{FullName="Existing",PersonalEmail="test@example.test",PreInterview=new()};
        Assert.Equal(0,PreInterviewQuestionnaire.Progress(input));input.PreInterview.Motivation="Answer";Assert.Equal(14,PreInterviewQuestionnaire.Progress(input));
    }
    [Fact] public void Legacy_JSON_still_loads_without_new_fields_and_new_answers_round_trip()
    {
        var legacy=JsonSerializer.Deserialize<RecruitmentInput>("{\"FullName\":\"Original\",\"Skills\":\"Legacy notes\",\"Education\":[{\"Institution\":\"College\",\"EducationLevelId\":1}]}")!;
        Assert.Null(legacy.PreInterview);legacy.PreInterview=Answers();
        var restored=JsonSerializer.Deserialize<RecruitmentInput>(JsonSerializer.Serialize(legacy))!;
        Assert.Equal("Legacy notes",restored.Skills);Assert.Equal("College",Assert.Single(restored.Education).Institution);Assert.Equal(legacy.PreInterview.Motivation,restored.PreInterview!.Motivation);
    }
    [Fact] public void Questionnaire_errors_have_readable_field_labels()
    { Assert.Equal("Problem-solving example",RecruitmentPublicValidation.LabelFor("Input.PreInterview.ProblemSolving")); }
}
