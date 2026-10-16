using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class WorkingCalendarService
{
    private readonly HrmsDbContext _context;

    public WorkingCalendarService(HrmsDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyDictionary<DayOfWeek, CompanyWorkingDay>> GetBranchScheduleAsync(
        long companyId,
        long? branchId,
        CancellationToken ct = default
    )
    {
        var schedule = (await GetScheduleAsync(companyId, ct)).ToDictionary(
            x => x.Key,
            x => x.Value
        );
        if (branchId.HasValue)
            foreach (
                var row in await _context
                    .CompanyWorkingDays.Where(x =>
                        x.CompanyId == companyId && x.BranchId == branchId
                    )
                    .ToListAsync(ct)
            )
                schedule[row.DayOfWeek] = row;
        return schedule;
    }

    public async Task EnsureDefaultScheduleAsync(
        long companyId,
        CancellationToken cancellationToken = default
    )
    {
        var existing = await _context
            .CompanyWorkingDays.Where(x => x.CompanyId == companyId && x.BranchId == null)
            .ToListAsync(cancellationToken);

        if (existing.Count == 7)
            return;

        var defaults = new Dictionary<DayOfWeek, bool>
        {
            [DayOfWeek.Sunday] = false,
            [DayOfWeek.Monday] = true,
            [DayOfWeek.Tuesday] = true,
            [DayOfWeek.Wednesday] = true,
            [DayOfWeek.Thursday] = true,
            [DayOfWeek.Friday] = true,
            [DayOfWeek.Saturday] = false,
        };

        foreach (var pair in defaults)
        {
            if (existing.Any(x => x.DayOfWeek == pair.Key))
                continue;

            _context.CompanyWorkingDays.Add(
                new CompanyWorkingDay
                {
                    CompanyId = companyId,
                    DayOfWeek = pair.Key,
                    IsWorkingDay = pair.Value,
                    WorkingHours = 8m,
                }
            );
        }

        await _context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<DayOfWeek, CompanyWorkingDay>> GetScheduleAsync(
        long companyId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureDefaultScheduleAsync(companyId, cancellationToken);

        var rows = await _context
            .CompanyWorkingDays.Where(x => x.CompanyId == companyId && x.BranchId == null)
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(x => x.DayOfWeek);
    }

    public async Task<int> CountWorkingDaysAsync(
        long companyId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken = default,
        long? branchId = null
    )
    {
        if (start.Date > end.Date)
            return 0;

        var schedule = await GetBranchScheduleAsync(companyId, branchId, cancellationToken);
        var company = await _context
            .Companies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == companyId, cancellationToken);

        var holidays = await GetHolidayDatesAsync(
            companyId,
            company?.State,
            start,
            end,
            cancellationToken
        );

        var count = 0;
        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
        {
            if (
                schedule.TryGetValue(date.DayOfWeek, out var rule)
                && rule.IsWorkingDay
                && !holidays.Contains(date)
            )
            {
                count++;
            }
        }

        return count;
    }

    public async Task<decimal> CountWorkingDaysAsDecimalAsync(
        long companyId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken = default
    )
    {
        return await CountWorkingDaysAsync(companyId, start, end, cancellationToken);
    }

    public async Task<HashSet<DateTime>> GetHolidayDatesAsync(
        long companyId,
        string? companyState,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken = default
    )
    {
        var state = companyState?.Trim();

        // Load holidays explicitly dated in the requested range plus recurring
        // holidays. Recurring entries are expanded into the requested year.
        var rows = await _context
            .PublicHolidays.AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId
                && (x.Date >= start.Date && x.Date <= end.Date || x.IsRecurringYearly)
            )
            .ToListAsync(cancellationToken);

        var result = new HashSet<DateTime>();

        foreach (var holiday in rows)
        {
            var stateMatches =
                string.Equals(holiday.ApplicableState, "ALL", StringComparison.OrdinalIgnoreCase)
                || (
                    !string.IsNullOrWhiteSpace(state)
                    && string.Equals(
                        holiday.ApplicableState,
                        state,
                        StringComparison.OrdinalIgnoreCase
                    )
                );

            if (!stateMatches)
                continue;

            if (holiday.IsRecurringYearly)
            {
                for (var year = start.Year; year <= end.Year; year++)
                {
                    DateTime recurringDate;
                    try
                    {
                        recurringDate = new DateTime(year, holiday.Date.Month, holiday.Date.Day);
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        continue;
                    }

                    if (recurringDate >= start.Date && recurringDate <= end.Date)
                        result.Add(recurringDate.Date);
                }
            }
            else if (holiday.Date.Date >= start.Date && holiday.Date.Date <= end.Date)
            {
                result.Add(holiday.Date.Date);
            }
        }

        return result;
    }

    public async Task<int> CountEmployeeWorkingDaysAsync(
        long companyId,
        long employeeId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken = default
    )
    {
        if (start.Date > end.Date)
            return 0;

        var company = await _context
            .Companies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == companyId, cancellationToken);

        if (company == null)
            throw new InvalidOperationException("The company was not found.");

        var holidays = await GetHolidayDatesAsync(
            companyId,
            company.State,
            start,
            end,
            cancellationToken
        );

        var shiftService = new ShiftScheduleService(_context);
        var count = 0;

        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Public holidays are excluded from ordinary working-day counts.
            if (holidays.Contains(date.Date))
                continue;

            var resolved = await shiftService.ResolveForEmployeeAsync(
                companyId,
                employeeId,
                DateOnly.FromDateTime(date),
                cancellationToken
            );

            if (resolved.IsWorkingDay)
                count++;
        }

        return count;
    }

    public async Task<decimal> CalculateEmployeeLeaveDaysAsync(
        long companyId,
        long employeeId,
        DateTime from,
        DateTime to,
        bool isHalfDay,
        CancellationToken ct = default
    )
    {
        var shiftService = new ShiftScheduleService(_context); // or inject it

        decimal total = 0m;

        for (var date = from.Date; date <= to.Date; date = date.AddDays(1))
        {
            var resolved = await shiftService.ResolveForEmployeeAsync(
                companyId,
                employeeId,
                DateOnly.FromDateTime(date),
                ct
            );

            if (!resolved.IsWorkingDay)
                continue; // rest day per the employee's real schedule

            // keep your existing public-holiday check here, e.g.
            // if (await IsPublicHolidayForEmployeeAsync(companyId, employeeId, date, ct)) continue;

            total += 1m;
        }

        if (isHalfDay)
            return total > 0 && from.Date == to.Date ? 0.5m : 0m;

        return total;
    }

    public async Task<decimal> CalculateLeaveDaysAsync(
        long companyId,
        DateTime start,
        DateTime end,
        bool halfDay,
        CancellationToken cancellationToken = default
    )
    {
        var workingDays = await CountWorkingDaysAsync(companyId, start, end, cancellationToken);

        if (workingDays <= 0)
            return 0m;

        if (halfDay)
        {
            if (workingDays != 1)
                throw new InvalidOperationException(
                    "A half-day leave must fall on one working day. Weekends and public holidays do not count as leave days."
                );

            return 0.5m;
        }

        return workingDays;
    }
}
