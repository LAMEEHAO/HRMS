using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class InterviewCriterion
{
    public string Key { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string EvidencePrompt { get; set; } = "";
    public List<string> Anchors { get; set; } = ["", "", "", "", ""];
    public decimal Weight { get; set; } = 1;
    public bool Required { get; set; } = true;
    public bool AllowNotAssessed { get; set; }
}

public sealed class InterviewRating
{
    public string Key { get; set; } = "";
    public int? Score { get; set; }
    public bool NotAssessed { get; set; }
    [StringLength(2000)] public string? Evidence { get; set; }
}

public sealed class InterviewScorecardInput
{
    public long InterviewId { get; set; }
    public string? RowVersion { get; set; }
    public string? InterviewVersion { get; set; }
    public List<InterviewRating> Ratings { get; set; } = [];
    public long? RecommendationId { get; set; }
    [StringLength(2000)] public string? Strengths { get; set; }
    [StringLength(2000)] public string? Concerns { get; set; }
    [StringLength(2000)] public string? Comments { get; set; }
    public bool Submit { get; set; }
}

public sealed class InterviewTemplateInput
{
    public long? Id { get; set; }
    public string? RowVersion { get; set; }
    public string Name { get; set; } = "";
    public long? PositionId { get; set; }
    public long? VacancyId { get; set; }
    public int? RoundNo { get; set; }
    public bool IsActive { get; set; } = true;
    public List<InterviewCriterion> Criteria { get; set; } = InterviewScorecards.DefaultCriteria();
}

public static class InterviewScorecards
{
    public static List<InterviewCriterion> DefaultCriteria() =>
    [
        Criterion("competence", "Role-specific competence", "Knowledge and skills required by the vacancy.", "Describe a relevant piece of work and how you delivered it.",
            ["No relevant knowledge demonstrated", "Basic knowledge; substantial support needed", "Meets the role's core requirements", "Strong applied knowledge with clear evidence", "Deep expertise; explains sound tradeoffs and results"]),
        Criterion("communication", "Communication", "Clear, accurate, job-relevant communication.", "Explain a complex task to someone unfamiliar with it.",
            ["Explanation remains unclear after clarification", "Partly clear; key details missing", "Clear explanation with appropriate detail", "Adapts explanation and checks understanding", "Communicates complex ideas precisely and handles questions thoughtfully"]),
        Criterion("problem-solving", "Problem-solving", "Identifying, investigating and resolving work problems.", "Describe a difficult problem, your reasoning and the outcome.",
            ["No relevant approach demonstrated", "Approach needs substantial guidance", "Logical approach with a workable solution", "Compares options and verifies the outcome", "Handles ambiguity, tests assumptions and explains lessons"]),
        Criterion("collaboration", "Collaboration and job-related values", "Working respectfully with others and taking responsibility.", "Describe a disagreement at work or in a project and how you handled it.",
            ["No relevant collaborative behaviour demonstrated", "Limited listening or shared responsibility", "Works respectfully and meets commitments", "Resolves disagreements and supports shared goals", "Builds effective collaboration with concrete, sustained results"])
    ];
    private static InterviewCriterion Criterion(string key, string name, string description, string prompt, List<string> anchors) =>
        new() { Key = key, Name = name, Description = description, EvidencePrompt = prompt, Anchors = anchors };
    public static List<T> Read<T>(string? json) => string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<T>>(json) ?? [];
    public static string Recommendation(string code) => code switch
    {
        "STRONG_HIRE" => Loc.T("Strong Yes (Hire)"), "HIRE" => Loc.T("Yes (Hire / Proceed)"), "FURTHER_INTERVIEW" => Loc.T("Further Interview Required"), "HOLD" => Loc.T("Hold / Neutral"), "NO_HIRE" => Loc.T("No (Reject)"), "STRONG_NO_HIRE" => Loc.T("Strong No (Reject)"), _ => code.Replace('_', ' ')
    };
    public static IEnumerable<(string Field, string Message)> ValidateTemplate(InterviewTemplateInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 150) yield return ("Name", Loc.T("Enter a template name of up to 150 characters."));
        if (input.RoundNo is < 1 or > 100) yield return ("RoundNo", Loc.T("Enter a round from 1 to 100, or leave it blank."));
        if (input.Criteria.Count is < 1 or > 20) yield return ("Criteria", Loc.T("Include between 1 and 20 criteria."));
        if (input.Criteria.Select(c => c.Key).Distinct().Count() != input.Criteria.Count) yield return ("Criteria", Loc.T("Criterion identifiers must be unique."));
        for (var n = 0; n < input.Criteria.Count; n++)
        {
            var c = input.Criteria[n]; var field = $"Criteria[{n}]";
            if (string.IsNullOrWhiteSpace(c.Key) || c.Key.Length > 64) yield return (field + ".Key", Loc.T("Invalid criterion identifier."));
            if (string.IsNullOrWhiteSpace(c.Name) || c.Name.Length > 150) yield return (field + ".Name", Loc.T("Enter a criterion name of up to 150 characters."));
            if (string.IsNullOrWhiteSpace(c.Description) || c.Description.Length > 1000) yield return (field + ".Description", Loc.T("Describe the criterion in up to 1000 characters."));
            if (string.IsNullOrWhiteSpace(c.EvidencePrompt) || c.EvidencePrompt.Length > 1000) yield return (field + ".EvidencePrompt", Loc.T("Enter an evidence prompt of up to 1000 characters."));
            if (c.Weight is <= 0 or > 100 || decimal.Round(c.Weight, 2) != c.Weight) yield return (field + ".Weight", Loc.T("Use a weight from 0.01 to 100 with at most two decimal places."));
            if (c.Anchors.Count != 5 || c.Anchors.Any(a => string.IsNullOrWhiteSpace(a) || a.Length > 500)) yield return (field + ".Anchors", Loc.T("Provide scoring guidance for each rating 1–5 (up to 500 characters each)."));
        }
    }
    public static IEnumerable<(string Field, string Message)> Validate(IReadOnlyList<InterviewCriterion> criteria, InterviewScorecardInput input)
    {
        if (input.Ratings.Count != criteria.Count || input.Ratings.Select(r => r.Key).Distinct().Count() != input.Ratings.Count
            || input.Ratings.Any(r => !criteria.Any(c => c.Key == r.Key)))
        { yield return ("", Loc.T("The scorecard criteria changed. Reload the interview before saving.")); yield break; }
        for (var n = 0; n < input.Ratings.Count; n++)
        {
            var r = input.Ratings[n]; var c = criteria.Single(c => c.Key == r.Key); var field = $"Ratings[{n}]";
            if (r.Score is < 1 or > 5) yield return (field + ".Score", Loc.T("Choose a rating from 1 to 5."));
            if (r.NotAssessed && (!c.AllowNotAssessed || r.Score.HasValue)) yield return (field + ".Score", Loc.T("Choose either a rating or permitted Not assessed."));
            if (r.Evidence?.Length > 2000) yield return (field + ".Evidence", Loc.T("Limit evidence to 2000 characters."));
            if (!input.Submit) continue;
            if (c.Required && !r.Score.HasValue && !r.NotAssessed) yield return (field + ".Score", Loc.T("Assess {0} before submitting.", c.Name));
            if ((r.Score.HasValue || r.NotAssessed) && string.IsNullOrWhiteSpace(r.Evidence)) yield return (field + ".Evidence", r.NotAssessed ? Loc.T("Explain why this criterion was not assessed.") : Loc.T("Record evidence supporting this rating."));
        }
        if (input.Submit && !input.RecommendationId.HasValue) yield return ("RecommendationId", Loc.T("Choose your recommendation."));
        if (input.Strengths?.Length > 2000 || input.Concerns?.Length > 2000 || input.Comments?.Length > 2000) yield return ("Comments", Loc.T("Limit each comments field to 2000 characters."));
    }
    public static decimal? Average(IReadOnlyList<InterviewCriterion> criteria, IReadOnlyList<InterviewRating> ratings)
    {
        var scored = criteria.Join(ratings.Where(r => r.Score.HasValue && !r.NotAssessed), c => c.Key, r => r.Key,
            (c, r) => (Weight: c.Weight, Score: r.Score!.Value)).ToArray();
        return scored.Length == 0 ? null : decimal.Round(scored.Sum(r => r.Score * r.Weight) / scored.Sum(r => r.Weight), 3, MidpointRounding.AwayFromZero);
    }
}
