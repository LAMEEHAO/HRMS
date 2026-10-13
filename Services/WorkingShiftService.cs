using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record ShiftInput(string Name, TimeOnly Start, TimeOnly End, int BreakMinutes);

// Shifts replace the single "working hours" number. CompanyWorkingDay.WorkingHours/IsWorkingDay
// are derived from the shifts so leave and payroll keep working unchanged.
public sealed class WorkingShiftService(HrmsDbContext db)
{
    public async Task<string?> SaveAsync(
        long companyId,
        DayOfWeek day,
        IReadOnlyList<ShiftInput> shifts,
        CancellationToken ct = default
    )
    {
        var spans = new List<(int S, int E)>();
        foreach (var s in shifts)
        {
            if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 60)
                return "Each shift needs a name (max 60 characters).";
            var start = (int)s.Start.ToTimeSpan().TotalMinutes;
            var end = (int)s.End.ToTimeSpan().TotalMinutes;
            if (end == start)
                return $"Shift '{s.Name}' must have different start and end times.";
            if (end < start)
                end += 1440; // overnight
            if (s.BreakMinutes < 0 || s.BreakMinutes >= end - start)
                return $"Shift '{s.Name}' has an invalid break.";
            spans.Add((start, end));
        }
        var ordered = spans.OrderBy(x => x.S).ToList();
        for (var i = 1; i < ordered.Count; i++)
            if (ordered[i].S < ordered[i - 1].E)
                return "Shifts on the same day cannot overlap.";

        var hours = shifts.Select((s, i) => (spans[i].E - spans[i].S - s.BreakMinutes) / 60m).Sum();
        await db
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.CompanyShifts.RemoveRange(
                    db.CompanyShifts.Where(x => x.CompanyId == companyId && x.DayOfWeek == day)
                );
                var order = 0;
                db.CompanyShifts.AddRange(
                    shifts.Select(s => new CompanyShift
                    {
                        CompanyId = companyId,
                        DayOfWeek = day,
                        Name = s.Name.Trim(),
                        StartTime = s.Start,
                        EndTime = s.End,
                        BreakMinutes = s.BreakMinutes,
                        SortOrder = order++,
                    })
                );
                var row = await db.CompanyWorkingDays.FirstOrDefaultAsync(
                    x => x.CompanyId == companyId && x.DayOfWeek == day,
                    ct
                );
                if (row == null)
                    db.CompanyWorkingDays.Add(
                        row = new CompanyWorkingDay { CompanyId = companyId, DayOfWeek = day }
                    );
                row.IsWorkingDay = shifts.Count > 0;
                row.WorkingHours = decimal.Round(hours, 2);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
        return null;
    }

    public Task<List<CompanyShift>> ListAsync(long companyId, CancellationToken ct = default) =>
        db
            .CompanyShifts.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.DayOfWeek)
            .ThenBy(x => x.SortOrder)
            .ToListAsync(ct);
}
