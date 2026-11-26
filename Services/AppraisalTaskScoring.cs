using HrmsLogin.Models;

namespace HrmsLogin.Services;

public sealed record TaskScoreItem(int Weight, bool Complete, bool? OnTime, int? Quality);
public sealed record TaskScoreBreakdown(int Eligible, int Completed, decimal? Completion, decimal? OnTime,
    decimal? Quality, decimal? Score, int Contribution, int CompletionWeight, int OnTimeWeight, int QualityWeight)
{
    public decimal Blend(decimal appraisal) => AppraisalScoring.Round(
        Score is decimal score ? (appraisal * (100 - Contribution) + score * Contribution) / 100 : appraisal);
}

public static class AppraisalTaskScoring
{
    public static TaskScoreBreakdown Calculate(IReadOnlyList<TaskScoreItem> items, AppraisalTaskPolicy policy)
    {
        var submitted = items.Where(x => x.OnTime.HasValue).ToList();
        var rated = items.Where(x => x.Complete && x.Quality.HasValue).ToList();
        decimal? completion = items.Count == 0 ? null : 100m * items.Where(x => x.Complete).Sum(x => x.Weight) / items.Sum(x => x.Weight);
        decimal? onTime = submitted.Count == 0 ? null : 100m * submitted.Where(x => x.OnTime == true).Sum(x => x.Weight) / submitted.Sum(x => x.Weight);
        decimal? quality = rated.Count == 0 ? null : rated.Sum(x => (decimal)x.Weight * x.Quality!.Value) / rated.Sum(x => x.Weight);
        var signals = new (decimal? Value, int Weight)[] { (completion, policy.Completion), (onTime, policy.OnTime), (quality * 20, policy.Quality) };
        var available = signals.Where(x => x.Value.HasValue).ToList();
        var weight = available.Sum(x => x.Weight);
        decimal? score = weight == 0 ? null : AppraisalScoring.Round(available.Sum(x => x.Value!.Value * x.Weight) / weight);
        return new(items.Count, items.Count(x => x.Complete), completion, onTime, quality, score,
            policy.Contribution, policy.Completion, policy.OnTime, policy.Quality);
    }
}
