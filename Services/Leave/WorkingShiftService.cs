using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record ShiftInput(string Name, TimeOnly Start, TimeOnly End, int BreakMinutes);

public sealed class WorkingShiftService(HrmsDbContext db)
{
    // Returns an error message, or null and the day's total paid hours.
    public static string? Validate(IReadOnlyList<ShiftInput> shifts, out decimal hours)
    {
        hours = 0m;

        var spans = new List<(int Index, int Start, int End)>();

        for (var i = 0; i < shifts.Count; i++)
        {
            var shift = shifts[i];

            if (string.IsNullOrWhiteSpace(shift.Name) || shift.Name.Length > 60)
                return Loc.T("Each shift needs a name (max 60 characters).");

            var start = (int)shift.Start.ToTimeSpan().TotalMinutes;
            var end = (int)shift.End.ToTimeSpan().TotalMinutes;

            if (start == end)
                return Loc.T("Shift '{0}' must have different start and end times.", shift.Name);

            if (end < start)
                end += 1440;

            if (shift.BreakMinutes < 0 || shift.BreakMinutes >= end - start)
                return Loc.T("Shift '{0}' has an invalid break.", shift.Name);

            spans.Add((i, start, end));

            hours += (end - start - shift.BreakMinutes) / 60m;
        }

        // Compare shifts across midnight as well as within the same day.
        for (var i = 0; i < spans.Count; i++)
        {
            for (var j = i + 1; j < spans.Count; j++)
            {
                var a = spans[i];
                var b = spans[j];

                // Test the second shift on its normal day and the following day.
                for (var offset = 0; offset <= 1440; offset += 1440)
                {
                    var bStart = b.Start + offset;
                    var bEnd = b.End + offset;

                    if (a.Start < bEnd && bStart < a.End)
                        return Loc.T("Shifts '{0}' and '{1}' overlap.", shifts[a.Index].Name, shifts[b.Index].Name);
                }
            }
        }

        if (hours > 24m)
            return Loc.T("A day cannot have more than 24 paid hours of shifts.");

        hours = decimal.Round(hours, 2);
        return null;
    }

    // Caller validates every day first; this saves all seven days atomically.
    public async Task SaveWeekAsync(
        long companyId,
        long? branchId,
        IReadOnlyDictionary<DayOfWeek, IReadOnlyList<ShiftInput>> week,
        CancellationToken ct = default
    )
    {
        await db
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                db.CompanyShifts.RemoveRange(
                    db.CompanyShifts.Where(x => x.CompanyId == companyId && x.BranchId == branchId)
                );
                var days = await db
                    .CompanyWorkingDays.Where(x =>
                        x.CompanyId == companyId && x.BranchId == branchId
                    )
                    .ToListAsync(ct);
                foreach (var day in Enum.GetValues<DayOfWeek>())
                {
                    var shifts = week.TryGetValue(day, out var s) ? s : [];
                    Validate(shifts, out var hours);
                    var order = 0;
                    db.CompanyShifts.AddRange(
                        shifts.Select(x => new CompanyShift
                        {
                            CompanyId = companyId,
                            BranchId = branchId,
                            DayOfWeek = day,
                            Name = x.Name.Trim(),
                            StartTime = x.Start,
                            EndTime = x.End,
                            BreakMinutes = x.BreakMinutes,
                            SortOrder = order++,
                        })
                    );
                    var row = days.FirstOrDefault(d => d.DayOfWeek == day);
                    if (row == null)
                        db.CompanyWorkingDays.Add(
                            row = new CompanyWorkingDay
                            {
                                CompanyId = companyId,
                                BranchId = branchId,
                                DayOfWeek = day,
                            }
                        );
                    row.IsWorkingDay = shifts.Count > 0; // IsWorkingDay/WorkingHours stay derived, so leave & payroll keep working
                    row.WorkingHours = hours;
                }
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
    }

    // Branch rows when the branch has its own calendar, otherwise the company default.
    public async Task<List<CompanyShift>> ListAsync(
        long companyId,
        long? branchId,
        CancellationToken ct = default
    )
    {
        if (branchId.HasValue)
        {
            var own = await db
                .CompanyShifts.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.BranchId == branchId)
                .OrderBy(x => x.DayOfWeek)
                .ThenBy(x => x.SortOrder)
                .ToListAsync(ct);
            if (own.Count > 0)
                return own;
        }
        return await db
            .CompanyShifts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.BranchId == null)
            .OrderBy(x => x.DayOfWeek)
            .ThenBy(x => x.SortOrder)
            .ToListAsync(ct);
    }
}
