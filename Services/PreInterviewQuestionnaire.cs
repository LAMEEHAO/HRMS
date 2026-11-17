using System.ComponentModel.DataAnnotations;
using System.Reflection;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class PreInterviewInput
{
    [Required, StringLength(1500), Display(Name = "Motivation for this role")]
    public string? Motivation { get; set; }
    [Required, StringLength(1500), Display(Name = "Relevant experience")]
    public string? RelevantExperience { get; set; }
    [Required, StringLength(1500), Display(Name = "Achievement and contribution")]
    public string? Achievement { get; set; }
    [Required, StringLength(1500), Display(Name = "Problem-solving example")]
    public string? ProblemSolving { get; set; }
    [Required, StringLength(1500), Display(Name = "Teamwork example")]
    public string? Teamwork { get; set; }
    [Required, StringLength(1500), Display(Name = "Role-relevant skills and tools")]
    public string? SkillsAndTools { get; set; }
    [StringLength(1000), Display(Name = "Skills to develop")]
    public string? DevelopmentGoals { get; set; }
    [StringLength(1000), Display(Name = "Work requirements / questions")]
    public string? WorkRequirements { get; set; }
    [StringLength(1000), Display(Name = "Preferred interview dates and times")]
    public string? InterviewAvailability { get; set; }
    [StringLength(1000), Display(Name = "Interview arrangements")]
    public string? InterviewArrangements { get; set; }
    [Url, StringLength(1000), Display(Name = "Portfolio or work sample URL")]
    public string? PortfolioUrl { get; set; }
    [StringLength(1500), Display(Name = "Questions for the interview panel")]
    public string? CandidateQuestions { get; set; }
}

public sealed class RecruitmentFieldRuleException(string field, string message) : EmployeeRuleException(message)
{
    public string Field { get; } = field;
}

public static class PreInterviewQuestionnaire
{
    public const string Version = "RECRUITMENT_PREINTERVIEW_V2";
    public static readonly string[] RequiredAnswers = [nameof(PreInterviewInput.Motivation), nameof(PreInterviewInput.RelevantExperience),
        nameof(PreInterviewInput.Achievement), nameof(PreInterviewInput.ProblemSolving), nameof(PreInterviewInput.Teamwork), nameof(PreInterviewInput.SkillsAndTools)];

    public static Dictionary<string, string> Errors(RecruitmentInput input, bool submitting)
    {
        var answers = input.PreInterview ?? new();
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(answers, new ValidationContext(answers), results, true);
        var errors = new Dictionary<string, string>();
        foreach (var result in results)
        foreach (var member in result.MemberNames)
        {
            var property = typeof(PreInterviewInput).GetProperty(member)!;
            var value = property.GetValue(answers) as string;
            if (!submitting && string.IsNullOrWhiteSpace(value)) continue;
            var label = property.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? member;
            errors[$"Input.PreInterview.{member}"] = string.IsNullOrWhiteSpace(value)
                ? Loc.T("Please answer: {0}.", Loc.T(label)) : result.ErrorMessage ?? Loc.T("Review {0}.", Loc.T(label));
        }
        if (!string.IsNullOrWhiteSpace(answers.PortfolioUrl)
            && (!Uri.TryCreate(answers.PortfolioUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")))
            errors["Input.PreInterview.PortfolioUrl"] = Loc.T("Use a complete HTTP or HTTPS portfolio link, or leave it blank.");
        if (submitting && !input.InformationDeclaration)
            errors["Input.InformationDeclaration"] = Loc.T("Confirm that your questionnaire answers are complete and accurate.");
        return errors;
    }

    public static int Progress(RecruitmentInput input)
    {
        var answered = RequiredAnswers.Count(name => !string.IsNullOrWhiteSpace(typeof(PreInterviewInput).GetProperty(name)!.GetValue(input.PreInterview ?? new()) as string));
        return (int)Math.Round((answered + (input.InformationDeclaration ? 1 : 0)) * 100d / (RequiredAnswers.Length + 1));
    }
}
