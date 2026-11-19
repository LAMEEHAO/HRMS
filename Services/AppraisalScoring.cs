using HrmsLogin.Services.Localization;
namespace HrmsLogin.Services;

public sealed class AppraisalRuleException(string message) : Exception(message);
public sealed record AppraisalMeasure(long Id, decimal Weight, decimal? Value, bool Required = true,
    bool NotApplicable = false, string? NotApplicableReason = null, string Direction = "RATING", decimal Minimum = 0, decimal Maximum = 5, decimal Target = 1);
public sealed record AppraisalSectionScore(long Id, decimal Weight, IReadOnlyList<AppraisalMeasure> Items);
public sealed record AppraisalContribution(long Id, decimal Normalized, decimal ExactContribution, decimal StoredContribution, decimal RoundingAdjustment);
public sealed record AppraisalScoreResult(decimal Total, IReadOnlyList<AppraisalContribution> Contributions);

/// <summary>Version 2 only. Legacy stored ratings are never run through this calculator.</summary>
public static class AppraisalScoring
{
    public const string Policy = "{\"engine\":2,\"official\":\"MANAGER\",\"cap\":100,\"rounding\":\"AwayFromZero\",\"precision\":2,\"optionalNa\":\"reweight-within-section\"}";
    public static decimal? KpiAttainment(decimal? actual, string direction, decimal target) =>
        actual.HasValue ? Normalize(new(0, 0, actual, Direction: direction, Target: target)) : null;

    public static decimal Normalize(AppraisalMeasure item)
    {
        if (item.NotApplicable)
        {
            if (item.Required || string.IsNullOrWhiteSpace(item.NotApplicableReason) || item.Value.HasValue)
                throw new AppraisalRuleException(Loc.T("Only optional items can be marked N/A, with a reason and no numeric value."));
            return 0;
        }
        if (item.Value is not decimal value) throw new AppraisalRuleException(Loc.T("Complete every item, or explicitly mark an optional item N/A with a reason."));
        if (value < 0) throw new AppraisalRuleException(Loc.T("Scores and actual results cannot be negative."));
        decimal normalized = item.Direction switch
        {
            "RATING" when item.Minimum >= 0 && item.Maximum > item.Minimum && value >= item.Minimum && value <= item.Maximum
                => 100m * (value - item.Minimum) / (item.Maximum - item.Minimum),
            "HIGHER" when item.Target > 0 => value >= item.Target ? 100 : 100m * value / item.Target,
            "LOWER" when item.Target > 0 => value <= item.Target ? 100 : 100m * item.Target / value,
            "MILESTONE" when value is 0 or 1 => value * 100,
            _ => throw new AppraisalRuleException(Loc.T("Check the target, direction and published rating range. Numeric targets must be positive; milestones use 0 or 1."))
        };
        return Math.Clamp(normalized, 0, 100);
    }
    public static decimal Section(IReadOnlyList<AppraisalMeasure> items)
    {
        if (items.Count == 0 || items.Any(x => x.Weight <= 0 || x.Weight > 100) || items.Sum(x => x.Weight) != 100)
            throw new AppraisalRuleException(Loc.T("Item weights within each section must total 100%."));
        foreach (var i in items) _ = Normalize(i);
        var applicable = items.Where(x => !x.NotApplicable).ToList();
        var weight = applicable.Sum(x => x.Weight);
        if (weight == 0) throw new AppraisalRuleException(Loc.T("At least one item in each section must apply."));
        return applicable.Sum(x => Normalize(x) * x.Weight) / weight;
    }
    public static AppraisalScoreResult Calculate(IReadOnlyList<AppraisalSectionScore> sections)
    {
        if (sections.Count == 0 || sections.Any(x => x.Weight <= 0 || x.Weight > 100) || sections.Sum(x => x.Weight) != 100 || sections.Select(x => x.Id).Distinct().Count() != sections.Count)
            throw new AppraisalRuleException(Loc.T("Section weights must total 100%, with unique sections."));
        var contributions = sections.Select(x => { var normalized = Section(x.Items); var exact = normalized * x.Weight / 100; return new AppraisalContribution(x.Id, normalized, exact, Round(exact), 0); }).ToList();
        var total = Round(contributions.Sum(x => x.ExactContribution));
        var residual = total - contributions.Sum(x => x.StoredContribution);
        if (residual != 0)
        {
            var recipient = contributions.OrderByDescending(x => x.ExactContribution).ThenBy(x => x.Id)
                .First(x => x.StoredContribution + residual is >= 0 and <= 100);
            var at = contributions.FindIndex(x => x.Id == recipient.Id);
            contributions[at] = recipient with { StoredContribution = recipient.StoredContribution + residual, RoundingAdjustment = residual };
        }
        return new(total, contributions);
    }
    public static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
