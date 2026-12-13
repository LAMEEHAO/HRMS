using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>Answers "which leave year is this date in?" for a company. Replaces date.Year in leave code.</summary>
public sealed class LeaveYearService(HrmsDbContext db)
{
    public sealed record Period(int Label, DateTime Start, DateTime End)
    {
        public int Days => (End.Date - Start.Date).Days + 1;
    }

    public static readonly string[] LabelModes = ["StartYear", "EndYear"];

    public async Task<LeaveYearSetting> GetSettingsAsync(
        long companyId,
        CancellationToken ct = default
    ) =>
        await db.Set<LeaveYearSetting>()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct)
        ?? new LeaveYearSetting { CompanyId = companyId };

    private static DateTime Anchor(LeaveYearSetting s, int year) =>
        new(year, s.StartMonth, s.StartDay);

    private static Period FromRule(LeaveYearSetting s, DateTime date)
    {
        var thisYear = Anchor(s, date.Year);
        var start = date >= thisYear ? thisYear : Anchor(s, date.Year - 1);
        var end = Anchor(s, start.Year + 1).AddDays(-1);
        return new Period(s.LabelBy == "EndYear" ? end.Year : start.Year, start, end);
    }

    /// <summary>The stored leave year containing the date, or one worked out from the rule (never overlapping stored years).</summary>
    public async Task<Period> GetPeriodAsync(
        long companyId,
        DateTime date,
        CancellationToken ct = default
    )
    {
        date = date.Date;
        var stored = await db.Set<LeavePeriod>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                p => p.CompanyId == companyId && p.StartDate <= date && p.EndDate >= date,
                ct
            );
        if (stored != null)
            return new Period(stored.Label, stored.StartDate, stored.EndDate);

        var rule = FromRule(await GetSettingsAsync(companyId, ct), date);

        var prevEnd = await db.Set<LeavePeriod>()
            .Where(p => p.CompanyId == companyId && p.EndDate < date)
            .MaxAsync(p => (DateTime?)p.EndDate, ct);
        var nextStart = await db.Set<LeavePeriod>()
            .Where(p => p.CompanyId == companyId && p.StartDate > date)
            .MinAsync(p => (DateTime?)p.StartDate, ct);

        var start = prevEnd is { } pe && rule.Start <= pe ? pe.AddDays(1) : rule.Start;
        var end = nextStart is { } ns && rule.End >= ns ? ns.AddDays(-1) : rule.End;
        return new Period(rule.Label, start, end);
    }

    public async Task<Period?> GetByLabelAsync(
        long companyId,
        int label,
        CancellationToken ct = default
    )
    {
        var p = await db.Set<LeavePeriod>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.CompanyId == companyId && x.Label == label, ct);
        return p == null ? null : new Period(p.Label, p.StartDate, p.EndDate);
    }

    /// <summary>Splits a leave request that crosses a year-end into one part per leave year.</summary>
    public async Task<List<(Period Period, DateTime From, DateTime To)>> SplitAsync(
        long companyId,
        DateTime from,
        DateTime to,
        CancellationToken ct = default
    )
    {
        var parts = new List<(Period, DateTime, DateTime)>();
        var cur = from.Date;
        while (cur <= to.Date)
        {
            var p = await GetPeriodAsync(companyId, cur, ct);
            var end = to.Date < p.End ? to.Date : p.End;
            parts.Add((p, cur, end));
            cur = end.AddDays(1);
        }
        return parts;
    }

    public async Task<Dictionary<int, decimal>> WorkingDaysByYearAsync(
        WorkingCalendarService calendar, long companyId, long employeeId,
        DateTime from, DateTime to, bool halfDay, CancellationToken ct = default)
    {
        var quantities = new Dictionary<int, decimal>();
        if (halfDay)
        {
            var days = await calendar.CalculateLeaveDaysForEmployeeAsync(employeeId, from, to, true, ct);
            if (days == 0) return quantities;
        }
        foreach (var part in await SplitAsync(companyId, from, to, ct))
        {
            var days = await calendar.CalculateLeaveDaysForEmployeeAsync(employeeId, part.From, part.To, halfDay, ct);
            if (days > 0)
                quantities[part.Period.Label] = quantities.GetValueOrDefault(part.Period.Label) + days;
        }
        return quantities;
    }

    /// <summary>Stores a computed period so its label stays fixed even if the rule changes later.</summary>
    public async Task EnsureStoredAsync(
        long companyId,
        Period period,
        CancellationToken ct = default
    )
    {
        var exists = await db.Set<LeavePeriod>()
            .AnyAsync(
                p =>
                    p.CompanyId == companyId
                    && (
                        p.Label == period.Label
                        || (p.StartDate <= period.End && p.EndDate >= period.Start)
                    ),
                ct
            );
        if (exists)
            return;

        db.Add(
            new LeavePeriod
            {
                CompanyId = companyId,
                Label = period.Label,
                StartDate = period.Start,
                EndDate = period.End,
            }
        );
        await db.SaveChangesAsync(ct);
    }

    public async Task EnsureCurrentAndNextAsync(long companyId, CancellationToken ct = default)
    {
        var current = await GetPeriodAsync(companyId, DateTime.Today, ct);
        await EnsureStoredAsync(companyId, current, ct);
        var next = await GetPeriodAsync(companyId, current.End.AddDays(1), ct);
        await EnsureStoredAsync(companyId, next, ct);
    }

    private Task<bool> HasBalancesAsync(long companyId, int label, CancellationToken ct) =>
        db.Set<LeaveBalance>()
            .AnyAsync(
                b =>
                    b.Year == label
                    && db.Employees.Any(e => e.Id == b.EmployeeID && e.CompanyId == companyId),
                ct
            );

    /// <summary>
    /// Changes the leave year from a future date. The current leave year ends the day before it
    /// (shorter or longer than 12 months), and the next three leave years follow the new rule.
    /// </summary>
    public async Task ChangeRuleAsync(
        long companyId,
        int startMonth,
        int startDay,
        string labelBy,
        DateTime firstNewStart,
        string user,
        CancellationToken ct = default
    )
    {
        firstNewStart = firstNewStart.Date;
        if (startMonth is < 1 or > 12)
            throw new InvalidOperationException("Choose a start month.");
        if (startDay is < 1 or > 28)
            throw new InvalidOperationException("The start day must be between 1 and 28.");
        if (!LabelModes.Contains(labelBy))
            throw new InvalidOperationException("Choose how leave years are named.");
        if (firstNewStart.Month != startMonth || firstNewStart.Day != startDay)
            throw new InvalidOperationException(
                "The first new leave year must start on the new start day."
            );

        var current = await GetPeriodAsync(companyId, DateTime.Today, ct);
        if (firstNewStart <= current.Start)
            throw new InvalidOperationException(
                $"The new leave year must start after the current one begins ({current.Start:dd MMM yyyy})."
            );

        await EnsureStoredAsync(companyId, current, ct);

        var future = await db.Set<LeavePeriod>()
            .Where(p => p.CompanyId == companyId && p.StartDate > current.Start)
            .ToListAsync(ct);
        foreach (var f in future)
            if (await HasBalancesAsync(companyId, f.Label, ct))
                throw new InvalidOperationException(
                    $"Leave balances already exist for {f.Label}. Remove them before changing the leave year."
                );
        db.Set<LeavePeriod>().RemoveRange(future);

        var cur = await db.Set<LeavePeriod>()
            .FirstAsync(p => p.CompanyId == companyId && p.Label == current.Label, ct);
        cur.EndDate = firstNewStart.AddDays(-1);

        var removed = future.Select(f => f.Id).ToHashSet();
        var used = (
            await db.Set<LeavePeriod>()
                .Where(p => p.CompanyId == companyId)
                .Select(p => new { p.Id, p.Label })
                .ToListAsync(ct)
        )
            .Where(x => !removed.Contains(x.Id))
            .Select(x => x.Label)
            .ToHashSet();

        var rule = new LeaveYearSetting
        {
            StartMonth = startMonth,
            StartDay = startDay,
            LabelBy = labelBy,
        };
        var start = firstNewStart;
        for (var i = 0; i < 3; i++)
        {
            var end = Anchor(rule, start.Year + 1).AddDays(-1);
            var label = labelBy == "EndYear" ? end.Year : start.Year;
            if (!used.Add(label))
                throw new InvalidOperationException(
                    $"The leave year starting {start:dd MMM yyyy} would be named {label}, which is already used. "
                        + $"Try naming leave years by their {(labelBy == "EndYear" ? "start" : "end")} year instead."
                );

            db.Add(
                new LeavePeriod
                {
                    CompanyId = companyId,
                    Label = label,
                    StartDate = start,
                    EndDate = end,
                }
            );
            start = end.AddDays(1);
        }

        var setting = await db.Set<LeaveYearSetting>()
            .FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
        if (setting == null)
            db.Add(setting = new LeaveYearSetting { CompanyId = companyId });
        setting.StartMonth = startMonth;
        setting.StartDay = startDay;
        setting.LabelBy = labelBy;
        setting.UpdatedAt = DateTime.UtcNow;
        setting.UpdatedBy = user;

        await db.SaveChangesAsync(ct);
    }

    public async Task<int> CurrentLabelAsync(long companyId, CancellationToken ct = default) =>
        (await GetPeriodAsync(companyId, DateTime.Today, ct)).Label;

    // The leave year a label means under the company's rule.
    private static Period FromLabel(LeaveYearSetting s, int label)
    {
        var startsOnJan1 = s.StartMonth == 1 && s.StartDay == 1;
        var start =
            s.LabelBy == "EndYear" && !startsOnJan1 ? Anchor(s, label - 1) : Anchor(s, label);
        var end = Anchor(s, start.Year + 1).AddDays(-1);
        return new Period(label, start, end);
    }

    /// <summary>The stored leave year for a label, creating it from the rule when it does not exist yet.</summary>
    public async Task<Period> EnsureLabelAsync(
        long companyId,
        int label,
        CancellationToken ct = default
    )
    {
        var stored = await GetByLabelAsync(companyId, label, ct);
        if (stored != null)
            return stored;

        var p = FromLabel(await GetSettingsAsync(companyId, ct), label);
        var overlaps = await db.Set<LeavePeriod>()
            .AnyAsync(
                x => x.CompanyId == companyId && x.StartDate <= p.End && x.EndDate >= p.Start,
                ct
            );
        if (overlaps)
            throw new InvalidOperationException(
                $"Leave year {label} would overlap an existing leave year. Check the Leave Year page."
            );

        db.Add(
            new LeavePeriod
            {
                CompanyId = companyId,
                Label = label,
                StartDate = p.Start,
                EndDate = p.End,
            }
        );
        await db.SaveChangesAsync(ct);
        return p;
    }
}
