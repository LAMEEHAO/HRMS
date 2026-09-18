using System.Globalization;
using HQHRMS.Data;
using HQHRMS.Models;
using Microsoft.EntityFrameworkCore;

namespace HQHRMS.Services;

/// <summary>
/// SiteKpiSnapshots is a one-row-per-site-per-month history table meant to
/// feed trend charts (e.g. "Collection Rate Trend"). Nothing wrote to it
/// before, so those charts always rendered empty. This helper keeps it in
/// sync with the live Site Operational KPI register: whenever a KPI with a
/// name we recognize (Collection Rate, Complaint SLA Compliance, Guard
/// Patrol Success, Resident Satisfaction) is saved, it upserts the matching
/// month's snapshot row instead of creating a new table.
/// </summary>
public static class SiteSnapshotSync
{
    public static async Task SyncAsync(HrmsDbContext db, SiteOperationalKpi kpi)
    {
        var setField = FieldSetterFor(kpi.MetricName);
        if (setField is null) return; // metric isn't one the trend charts track

        var periodMonth = ParsePeriod(kpi.Period);

        var snapshot = await db.SiteKpiSnapshots
            .FirstOrDefaultAsync(s => s.SiteId == kpi.SiteId && s.PeriodMonth == periodMonth);
        if (snapshot is null)
        {
            snapshot = new SiteKpiSnapshot { SiteId = kpi.SiteId, PeriodMonth = periodMonth };
            db.SiteKpiSnapshots.Add(snapshot);
        }

        setField(snapshot, kpi.ActualValue);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Records an actual collection-rate result for a site and reporting month.
    /// This is intentionally an upsert so correcting a month replaces that
    /// month's result rather than manufacturing a duplicate historical record.
    /// </summary>
    public static async Task RecordCollectionRateAsync(HrmsDbContext db, int siteId, DateTime periodMonth, decimal actualValue)
    {
        var month = new DateTime(periodMonth.Year, periodMonth.Month, 1);
        var snapshot = await db.SiteKpiSnapshots
            .FirstOrDefaultAsync(s => s.SiteId == siteId && s.PeriodMonth == month);
        if (snapshot is null)
        {
            snapshot = new SiteKpiSnapshot { SiteId = siteId, PeriodMonth = month };
            db.SiteKpiSnapshots.Add(snapshot);
        }

        snapshot.CollectionRatePercent = Math.Clamp(actualValue, 0, 100);
        await db.SaveChangesAsync();
    }

    static Action<SiteKpiSnapshot, decimal?>? FieldSetterFor(string metricName)
    {
        if (metricName.Contains("collection rate", StringComparison.OrdinalIgnoreCase))
            return (s, v) => s.CollectionRatePercent = v;
        if (metricName.Contains("complaint", StringComparison.OrdinalIgnoreCase) &&
            metricName.Contains("sla", StringComparison.OrdinalIgnoreCase))
            return (s, v) => s.ComplaintSlaPercent = v;
        if (metricName.Contains("patrol", StringComparison.OrdinalIgnoreCase))
            return (s, v) => s.GuardPatrolSuccessPercent = v;
        if (metricName.Contains("satisfaction", StringComparison.OrdinalIgnoreCase))
            return (s, v) => s.ResidentSatisfactionScore = v;
        return null;
    }

    /// <summary>Parses a free-text "Sep 2026" style period into the 1st of that month; falls back to the current month.</summary>
    static DateTime ParsePeriod(string? period)
    {
        if (!string.IsNullOrWhiteSpace(period) &&
            DateTime.TryParseExact(period.Trim(), "MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return new DateTime(parsed.Year, parsed.Month, 1);
        }
        var now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, 1);
    }
}
