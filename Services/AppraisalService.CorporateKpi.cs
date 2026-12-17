using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record CorporateKpiReading(long GoalId, long VersionId, int Version, decimal Target, decimal? Actual, DateTimeOffset RecordedAt, string? RecordedBy = null);

public sealed record CorporateKpiScoreRow(long Id, string Title, decimal Weight, decimal? Attainment, bool Required, bool Overdue)
{
    public decimal? Contribution => Attainment * Weight / 100;
}

public sealed record CorporateKpiSummary(IReadOnlyList<CorporateKpiScoreRow> Rows)
{
    public int TotalCount { get; init; }
    public decimal Weight => Rows.Sum(row => row.Weight);
    public decimal? Score
    {
        get
        {
            var measured = Rows.Where(row => row.Attainment.HasValue).ToList();
            return Weight == 100 && measured.Count > 0 && !Rows.Any(row => row.Required && !row.Attainment.HasValue)
                ? Math.Round(measured.Sum(row => row.Contribution!.Value) * 100 / measured.Sum(row => row.Weight), 2, MidpointRounding.AwayFromZero)
                : null;
        }
    }
}

public sealed partial class AppraisalService
{
    public async Task<CorporateKpiSummary> CorporateSummaryAsync(long cycleId, DateOnly today, CancellationToken ct)
    {
        var actor = await AccessAsync("corporate-kpi", ct);
        var rows = await (from goal in db.Set<AppraisalGoal>().AsNoTracking()
                          join version in db.Set<AppraisalGoalVersion>().AsNoTracking() on goal.PublishedVersionId equals version.Id
                          where goal.CompanyId == actor.CompanyId && goal.CycleId == cycleId && goal.Kind == "CORPORATE"
                              && goal.DeletedAt == null && goal.ArchivedAt == null && version.IsPublished && version.DeletedAt == null
                          orderby version.Title, goal.Id
                          select new { goal.Id, goal.ProgressActual, version.Title, version.Weight, version.IsRequired, version.DueDate, version.Direction, version.Target })
            .ToListAsync(ct);
        var total = await db.Set<AppraisalGoal>().AsNoTracking().CountAsync(goal =>
            goal.CompanyId == actor.CompanyId && goal.CycleId == cycleId && goal.Kind == "CORPORATE" &&
            goal.DeletedAt == null && goal.ArchivedAt == null, ct);
        return new CorporateKpiSummary(rows.Select(row =>
        {
            var attainment = AppraisalScoring.KpiAttainment(row.ProgressActual, row.Direction, row.Target);
            return new CorporateKpiScoreRow(row.Id, row.Title, row.Weight, attainment, row.IsRequired, row.DueDate <= today && attainment is not 100);
        }).ToList()) { TotalCount = total };
    }

    public async Task<ILookup<long, CorporateKpiReading>> CorporateMeasurementsAsync(long[] goalIds, CancellationToken ct)
    {
        var actor = await AccessAsync("corporate-kpi", ct);
        var readings = await (from goal in db.Set<AppraisalGoal>().AsNoTracking()
                              where goal.CompanyId == actor.CompanyId && goal.Kind == "CORPORATE" &&
                                  goal.DeletedAt == null && goalIds.Contains(goal.Id)
                              from reading in (
                                  from version in db.Set<AppraisalGoalVersion>().AsNoTracking()
                                  join measurement in db.Set<AppraisalKpiMeasurement>().AsNoTracking() on version.Id equals measurement.GoalVersionId
                                  where version.GoalId == goal.Id && version.IsPublished
                                  orderby measurement.Id descending
                                  select new { measurement, version }).Take(30)
                              select new CorporateKpiReading(goal.Id, reading.version.Id, reading.version.VersionNo, reading.version.Target,
                                  reading.measurement.Actual, reading.measurement.RecordedAt,
                                  (from account in db.Users.AsNoTracking()
                                   join employee in db.Employees.AsNoTracking() on account.EmployeeId equals employee.Id
                                   where account.Id == reading.measurement.RecordedBy && employee.CompanyId == actor.CompanyId
                                   select employee.FullName).FirstOrDefault())).ToListAsync(ct);
        return readings.ToLookup(row => row.GoalId);
    }

    private static bool SameMeasurement(AppraisalGoalVersion a, AppraisalGoalVersion b) =>
        a.Direction == b.Direction && a.RollupMode == b.RollupMode &&
        string.Equals(a.Unit.Trim(), b.Unit.Trim(), StringComparison.OrdinalIgnoreCase);

    private void RecordMeasurement(AppraisalActor actor, long versionId, decimal? actual, decimal? numerator = null, decimal? denominator = null)
        => db.Add(new AppraisalKpiMeasurement
        {
            GoalVersionId = versionId, Actual = actual, Numerator = numerator, Denominator = denominator,
            RecordedAt = DateTimeOffset.UtcNow, RecordedBy = actor.UserId
        });

    private async Task RefreshCorporateRollup(long parentVersionId, AppraisalActor actor, CancellationToken ct)
    {
        var parentId = await db.Set<AppraisalGoalVersion>().Where(v => v.Id == parentVersionId).Select(v => v.GoalId).SingleAsync(ct);
        var goal = await db.Set<AppraisalGoal>().SingleAsync(g => g.Id == parentId && g.CompanyId == actor.CompanyId && g.Kind == "CORPORATE", ct);
        if (goal.ArchivedAt.HasValue || goal.DeletedAt.HasValue || goal.PublishedVersionId is not long publishedId) return;
        var definition = await db.Set<AppraisalGoalVersion>().SingleAsync(v => v.Id == publishedId, ct);
        if (definition.RollupMode == "MANUAL") return;

        var sites = await (from site in db.Set<AppraisalGoal>()
                           join version in db.Set<AppraisalGoalVersion>() on site.PublishedVersionId equals version.Id
                           join parent in db.Set<AppraisalGoalVersion>() on version.ParentVersionId equals parent.Id
                           where parent.GoalId == goal.Id && site.CompanyId == goal.CompanyId && site.CycleId == goal.CycleId
                               && site.Kind == "SITE" && site.DeletedAt == null && version.IsPublished && version.DeletedAt == null
                           select new { site.BranchId, Version = version, Parent = parent,
                               Measurement = db.Set<AppraisalKpiMeasurement>().Where(m => m.GoalVersionId == version.Id)
                                   .OrderByDescending(m => m.Id).FirstOrDefault() }).ToListAsync(ct);

        decimal? actual = null;
        if (sites.Count > 0 && sites.Select(site => site.BranchId).Distinct().Count() == sites.Count &&
            sites.All(site => SameMeasurement(site.Parent, definition) &&
                string.Equals(site.Version.Unit.Trim(), definition.Unit.Trim(), StringComparison.OrdinalIgnoreCase) &&
                site.Measurement?.Actual != null))
        {
            if (definition.RollupMode == "SUM")
                actual = sites.Sum(site => site.Measurement!.Actual!.Value);
            else if (sites.All(site => site.Measurement!.Denominator > 0))
                actual = Math.Round(100 * sites.Sum(site => site.Measurement!.Numerator!.Value) /
                    sites.Sum(site => site.Measurement!.Denominator!.Value), 6);
        }
        if (actual > 1000000000m) actual = null;

        var previous = goal.ProgressActual;
        goal.ProgressActual = actual;
        // Stamp the parent even when the total is unchanged so simultaneous site writes cannot lose a rollup.
        Stamp(goal, actor);
        if (previous == actual) return;
        RecordMeasurement(actor, definition.Id, actual);
        Audit("AppraisalGoal", goal.Id, "Recalculate site rollup", actor, new { actual = previous }, new { actual });
    }
}
