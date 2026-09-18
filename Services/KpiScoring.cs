using HQHRMS.Models;

namespace HQHRMS.Services;

/// <summary>
/// Shared scoring logic that turns the individual KPIs a Building Manager / HR
/// enters into the "Site operational KPI register" into the single 0-100
/// "Overall Site Score" shown on the Site Operational KPI page and used to
/// rank sites on the Corporate KPI dashboard.
///
/// Previously the dashboards only looked at SiteKpiSnapshots (a separate,
/// batch-loaded table) and never read SiteOperationalKpis at all, so the
/// score stayed 0 no matter how many KPIs were added via "Add KPI".
/// </summary>
public static class KpiScoring
{
    // Metrics where a LOWER actual value is the good direction (e.g. turnover,
    // downtime). Matched by a case-insensitive substring of the metric name.
    static readonly string[] LowerIsBetterHints =
        ["turnover", "downtime", "defect", "delay", "vacancy", "absentee", "complaint volume"];

    static bool LowerIsBetter(string metricName) =>
        LowerIsBetterHints.Any(h => metricName.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Achievement of a single KPI against its target, clamped to 0-100.</summary>
    public static decimal Achievement(string metricName, decimal? actual, decimal? target)
    {
        var a = actual ?? 0;
        var t = target ?? 0;
        if (t == 0) return a > 0 ? 100 : 0;

        var ratio = LowerIsBetter(metricName)
            ? (a <= 0 ? 100 : t / a)   // e.g. actual turnover below target = good
            : a / t;                   // e.g. actual collection rate above target = good

        return Math.Clamp(ratio * 100, 0, 100);
    }

    /// <summary>
    /// Overall 0-100 score for a site: the average achievement of its active
    /// operational KPIs. Returns null when the site has no active KPIs yet,
    /// so callers can fall back to another source (e.g. historical snapshots).
    /// </summary>
    public static int? SiteScore(IEnumerable<SiteOperationalKpi> activeKpis)
    {
        var list = activeKpis.ToList();
        if (list.Count == 0) return null;
        var avg = list.Average(k => Achievement(k.MetricName, k.ActualValue, k.TargetValue));
        return (int)Math.Round(Math.Clamp(avg, 0, 100));
    }
}
