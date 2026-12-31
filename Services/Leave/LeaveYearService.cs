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
        WorkingCalendarService calendar,
        long companyId,
        long employeeId,
        DateTime from,
        DateTime to,
        bool halfDay,
        CancellationToken ct = default
    )
    {
        var quantities = new Dictionary<int, decimal>();
        if (halfDay)
        {
            var days = await calendar.CalculateLeaveDaysForEmployeeAsync(
                employeeId,
                from,
                to,
                true,
                ct
            );
            if (days == 0)
                return quantities;
        }
        foreach (var part in await SplitAsync(companyId, from, to, ct))
        {
            var days = await calendar.CalculateLeaveDaysForEmployeeAsync(
                employeeId,
                part.From,
                part.To,
                halfDay,
                ct
            );
            if (days > 0)
                quantities[part.Period.Label] =
                    quantities.GetValueOrDefault(part.Period.Label) + days;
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

        if (
            firstNewStart <= current.End
            && await db.LeaveApplications.AnyAsync(
                x =>
                    x.CompanyId == companyId
                    && x.ToDate >= firstNewStart
                    && x.FromDate <= current.End,
                ct
            )
        )
            throw new InvalidOperationException(
                "Leave has already been applied for dates that would move into the new leave year."
            );

        var future = await db.Set<LeavePeriod>()
            .Where(p => p.CompanyId == companyId && p.StartDate > current.Start)
            .ToListAsync(ct);
        foreach (var f in future)
            if (await IsLockedAsync(companyId, f, ct))
                throw new InvalidOperationException(
                    $"Leave year {f.Label} already has balances, carry-forward elections or leave applications. Remove them before changing the leave year."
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
        for (var i = 0; i < FutureYears; i++)
        {
            var end = Anchor(rule, start.Year + 1).AddDays(-1);
            var label = labelBy == "EndYear" ? end.Year : start.Year;
            if (!used.Add(label))
                throw new InvalidOperationException(
                    label == current.Label
                        ? $"The current leave year is already named {label}, so a new leave year starting {start:dd MMM yyyy} cannot also be {label}. Choose a start date at least one year later."
                        : $"The leave year starting {start:dd MMM yyyy} would be named {label}, which is already used."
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

    /// <summary>True when balances, carry elections or leave applications depend on this leave year.</summary>
    public async Task<bool> IsLockedAsync(
        long companyId,
        LeavePeriod p,
        CancellationToken ct = default
    ) =>
        await HasBalancesAsync(companyId, p.Label, ct)
        || await db.Set<LeaveCarryForwardElection>()
            .AnyAsync(x => x.CompanyId == companyId && x.FromYear == p.Label, ct)
        || await db.LeaveApplications.AnyAsync(
            x => x.CompanyId == companyId && x.FromDate <= p.EndDate && x.ToDate >= p.StartDate,
            ct
        );

    /// <summary>Moves the start of a future leave year (and the end of the one before it). Labels never change.</summary>
    public async Task EditStartAsync(
        long companyId,
        int label,
        DateTime newStart,
        CancellationToken ct = default
    )
    {
        newStart = newStart.Date;
        var today = DateTime.Today;
        var periods = db.Set<LeavePeriod>().Where(p => p.CompanyId == companyId);

        var b =
            await periods.FirstOrDefaultAsync(p => p.Label == label, ct)
            ?? throw new InvalidOperationException($"Leave year {label} does not exist.");
        if (b.StartDate <= today)
            throw new InvalidOperationException(
                "Only a leave year that has not started yet can be edited."
            );

        var a =
            await periods.FirstOrDefaultAsync(p => p.EndDate == b.StartDate.AddDays(-1), ct)
            ?? throw new InvalidOperationException(
                "There is no leave year before this one to adjust."
            );

        if (newStart <= today || newStart <= a.StartDate || newStart > b.EndDate)
            throw new InvalidOperationException(
                $"The new start must be after today and between {a.StartDate.AddDays(1):dd MMM yyyy} and {b.EndDate:dd MMM yyyy}."
            );

        if (await IsLockedAsync(companyId, b, ct))
            throw new InvalidOperationException(
                $"Leave year {b.Label} already has balances, elections or leave applications."
            );
        if (a.StartDate > today && await IsLockedAsync(companyId, a, ct))
            throw new InvalidOperationException(
                $"Leave year {a.Label} already has balances, elections or leave applications."
            );

        // Days that would change leave year must not already have leave applied for them.
        var lo = b.StartDate < newStart ? b.StartDate : newStart;
        var hi = b.StartDate < newStart ? newStart : b.StartDate; // exclusive
        if (
            await db.LeaveApplications.AnyAsync(
                x => x.CompanyId == companyId && x.FromDate < hi && x.ToDate >= lo,
                ct
            )
        )
            throw new InvalidOperationException(
                "Leave has already been applied for dates that would move to another leave year."
            );

        a.EndDate = newStart.AddDays(-1);
        b.StartDate = newStart;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Removes unlocked future leave years and regenerates them from the saved rule.</summary>
    public async Task<int> ResetFutureAsync(long companyId, CancellationToken ct = default)
    {
        var current = await GetPeriodAsync(companyId, DateTime.Today, ct);
        await EnsureStoredAsync(companyId, current, ct);

        var future = await db.Set<LeavePeriod>()
            .Where(p => p.CompanyId == companyId && p.StartDate > current.End)
            .ToListAsync(ct);
        foreach (var f in future)
            if (await IsLockedAsync(companyId, f, ct))
                throw new InvalidOperationException(
                    $"Leave year {f.Label} already has balances, elections or leave applications. Remove them before resetting."
                );

        db.Set<LeavePeriod>().RemoveRange(future);
        await db.SaveChangesAsync(ct);
        await EnsureFutureYearsAsync(companyId, FutureYears, ct);
        return future.Count;
    }

    public const int FutureYears = 3;

    /// <summary>Stores the current leave year and the next <paramref name="count"/> from the rule.</summary>
    public async Task EnsureFutureYearsAsync(
        long companyId,
        int count = FutureYears,
        CancellationToken ct = default
    )
    {
        var period = await GetPeriodAsync(companyId, DateTime.Today, ct);
        await EnsureStoredAsync(companyId, period, ct);
        for (var i = 0; i < count; i++)
        {
            period = await GetPeriodAsync(companyId, period.End.AddDays(1), ct);
            await EnsureStoredAsync(companyId, period, ct);
        }
    }
}
