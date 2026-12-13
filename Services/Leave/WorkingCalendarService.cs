using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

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
            cancellationToken,
            branchId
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
        CancellationToken cancellationToken = default,
        long? branchId = null
    )
    {
        var state = companyState?.Trim();

        // Load holidays explicitly dated in the requested range plus recurring
        // holidays. Recurring entries are expanded into the requested year.
        var rows = await _context
            .PublicHolidays.AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId && (x.BranchId == null || x.BranchId == branchId)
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

    // =========================================================
    // EMPLOYEE WORK PATTERN (employee shift, else department shift, else company calendar)
    // =========================================================

    /// <summary>
    /// The weekly pattern that applies to one employee, most specific first: the active shift
    /// assigned to the employee, then the active shift assigned to the employee's department,
    /// otherwise the company default working calendar.
    /// </summary>
    public sealed class WorkPattern
    {
        public long CompanyId { get; init; }
        public long? ShiftId { get; init; }
        public long? BranchId { get; set; }
        public string Source { get; init; } = "Company working calendar";
        public IReadOnlyDictionary<DayOfWeek, bool> WorkingDays { get; init; } =
            new Dictionary<DayOfWeek, bool>();
        public IReadOnlyDictionary<DayOfWeek, decimal> WorkingHours { get; init; } =
            new Dictionary<DayOfWeek, decimal>();

        /// <summary>"09:00–18:00" for working days that have a start and end time.</summary>
        public IReadOnlyDictionary<DayOfWeek, string> WorkingTimes { get; init; } =
            new Dictionary<DayOfWeek, string>();
        public bool ObservePublicHolidays { get; init; } = true;
        public decimal RestDayDeductionDays { get; init; }
        public decimal HolidayDeductionDays { get; init; }

        public bool IsWorkingWeekday(DayOfWeek day) =>
            WorkingDays.TryGetValue(day, out var working) && working;
    }

    public async Task<WorkPattern> GetEmployeePatternAsync(
        long employeeId,
        CancellationToken ct = default
    )
    {
        var employee = await _context
            .Employees.AsNoTracking()
            .Where(x => x.Id == employeeId)
            .Select(x => new { x.CompanyId, x.DepartmentId })
            .FirstOrDefaultAsync(ct);

        if (employee == null)
            throw new InvalidOperationException(Loc.T("Employee {0} was not found.", employeeId));

        return await ResolveEmployeePatternAsync(
            employee.CompanyId,
            employeeId,
            employee.DepartmentId,
            ct
        );
    }

    /// <summary>Employee shift, else department shift, else the company working calendar.</summary>
    public async Task<WorkPattern> ResolveEmployeePatternAsync(
        long companyId,
        long employeeId,
        long departmentId,
        CancellationToken ct = default
    )
    {
        var pattern = await ResolveEmployeeShiftPatternAsync(companyId, employeeId, departmentId, ct)
            ?? await GetCompanyPatternAsync(companyId, ct);
        pattern.BranchId = await _context.Employees.AsNoTracking()
            .Where(e => e.Id == employeeId && e.CompanyId == companyId)
            .Select(e => (long?)e.BranchId).FirstOrDefaultAsync(ct);
        return pattern;
    }

    /// <summary>
    /// The shift that applies to the employee (their own shift first, then their department's),
    /// or null when neither exists. Read-only: never touches the company calendar rows.
    /// </summary>
    public async Task<WorkPattern?> ResolveEmployeeShiftPatternAsync(
        long companyId,
        long employeeId,
        long departmentId,
        CancellationToken ct = default
    )
    {
        var own = await _context
            .DepartmentShifts.AsNoTracking()
            .Include(x => x.Days)
            .Where(x =>
                x.CompanyId == companyId
                && x.IsActive
                && _context.DepartmentShiftEmployees.Any(a =>
                    a.ShiftId == x.Id && a.CompanyId == companyId && a.EmployeeId == employeeId
                )
            )
            .FirstOrDefaultAsync(ct);

        if (own != null)
            return BuildPattern(own, "Employee shift");

        var departmentShift = await GetDepartmentShiftPatternAsync(companyId, departmentId, ct);

        if (departmentShift != null)
            return departmentShift;

        return await GetDefaultShiftPatternAsync(companyId, ct);
    }

    public async Task<WorkPattern> GetDepartmentPatternAsync(
        long companyId,
        long departmentId,
        CancellationToken ct = default
    ) =>
        await GetDepartmentShiftPatternAsync(companyId, departmentId, ct)
        ?? await GetDefaultShiftPatternAsync(companyId, ct)
        ?? await GetCompanyPatternAsync(companyId, ct);

    public async Task<WorkPattern?> GetDefaultShiftPatternAsync(
        long companyId,
        CancellationToken ct = default
    )
    {
        var shift = await _context
            .DepartmentShifts.AsNoTracking()
            .Include(x => x.Days)
            .Where(x => x.CompanyId == companyId && x.IsActive && x.IsDefault)
            .FirstOrDefaultAsync(ct);

        return shift == null ? null : BuildPattern(shift, "Company default shift");
    }

    private async Task<WorkPattern> GetCompanyPatternAsync(long companyId, CancellationToken ct)
    {
        var schedule = await GetScheduleAsync(companyId, ct);
        return new WorkPattern
        {
            CompanyId = companyId,
            Source = Loc.T("Company working calendar"),
            WorkingDays = Enum.GetValues<DayOfWeek>()
                .ToDictionary(
                    d => d,
                    d => schedule.TryGetValue(d, out var row) && row.IsWorkingDay
                ),
            WorkingHours = Enum.GetValues<DayOfWeek>()
                .ToDictionary(
                    d => d,
                    d => schedule.TryGetValue(d, out var row) ? row.WorkingHours : 0m
                ),
            ObservePublicHolidays = true,
        };
    }

    /// <summary>
    /// The active shift assigned to the department, or null when the department has none.
    /// Read-only: unlike GetDepartmentPatternAsync it never touches the company calendar rows.
    /// </summary>
    public async Task<WorkPattern?> GetDepartmentShiftPatternAsync(
        long companyId,
        long departmentId,
        CancellationToken ct = default
    )
    {
        var shift = await _context
            .DepartmentShifts.AsNoTracking()
            .Include(x => x.Days)
            .Where(x =>
                x.CompanyId == companyId
                && x.IsActive
                && _context.DepartmentShiftDepartments.Any(a =>
                    a.ShiftId == x.Id && a.DepartmentId == departmentId
                )
            )
            .FirstOrDefaultAsync(ct);

        return shift == null ? null : BuildPattern(shift, "Department shift");
    }

    private static WorkPattern BuildPattern(DepartmentShift shift, string sourcePrefix)
    {
        // A weekday missing from the shift is treated as a rest day.
        DepartmentShiftDay? Day(DayOfWeek d) => shift.Days.FirstOrDefault(x => x.DayOfWeek == d);

        var days = Enum.GetValues<DayOfWeek>();
        return new WorkPattern
        {
            CompanyId = shift.CompanyId,
            ShiftId = shift.Id,
            Source = $"{Loc.T(sourcePrefix)}: {shift.Name}",
            WorkingDays = days.ToDictionary(d => d, d => Day(d)?.IsWorkingDay ?? false),
            WorkingHours = days.ToDictionary(d => d, d => Day(d)?.WorkingHours ?? 0m),
            WorkingTimes = days.Where(d =>
                    Day(d) is { IsWorkingDay: true, StartTime: not null, EndTime: not null }
                )
                .ToDictionary(
                    d => d,
                    d =>
                        $"{ShiftTime.Format(Day(d)!.StartTime)}–{ShiftTime.Format(Day(d)!.EndTime)}"
                ),
            ObservePublicHolidays = shift.ObservePublicHolidays,
            RestDayDeductionDays = shift.RestDayDeductionDays,
            HolidayDeductionDays = shift.HolidayDeductionDays,
        };
    }

    private async Task<HashSet<DateTime>> GetPatternHolidaysAsync(
        WorkPattern pattern,
        DateTime start,
        DateTime end,
        CancellationToken ct
    )
    {
        if (!pattern.ObservePublicHolidays || start.Date > end.Date)
            return new HashSet<DateTime>();

        var state = await _context
            .Companies.AsNoTracking()
            .Where(x => x.Id == pattern.CompanyId)
            .Select(x => x.State)
            .FirstOrDefaultAsync(ct);

        return await GetHolidayDatesAsync(pattern.CompanyId, state, start, end, ct, pattern.BranchId);
    }

    /// <summary>Working days (not a rest day, not an observed holiday) in the range.</summary>
    internal async Task<HashSet<DateTime>> ListWorkingDatesAsync(long employeeId, DateTime start, DateTime end, CancellationToken ct)
    {
        var pattern = await GetEmployeePatternAsync(employeeId, ct);
        var holidays = await GetPatternHolidaysAsync(pattern, start, end, ct);
        var workingDays = new HashSet<DateTime>();
        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
            if (pattern.IsWorkingWeekday(date.DayOfWeek) && !holidays.Contains(date))
                workingDays.Add(date);
        return workingDays;
    }

    public async Task<int> CountWorkingDaysAsync(
        WorkPattern pattern,
        DateTime start,
        DateTime end,
        CancellationToken ct = default
    )
    {
        if (start.Date > end.Date)
            return 0;

        var holidays = await GetPatternHolidaysAsync(pattern, start, end, ct);
        var count = 0;
        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
            if (pattern.IsWorkingWeekday(date.DayOfWeek) && !holidays.Contains(date))
                count++;
        return count;
    }

    public async Task<int> CountWorkingDaysForEmployeeAsync(
        long employeeId,
        DateTime start,
        DateTime end,
        CancellationToken ct = default
    ) => await CountWorkingDaysAsync(await GetEmployeePatternAsync(employeeId, ct), start, end, ct);

    /// <summary>Same rules as CalculateLeaveDaysAsync, but using the employee's own shift.</summary>
    public async Task<decimal> CalculateLeaveDaysForEmployeeAsync(
        long employeeId,
        DateTime start,
        DateTime end,
        bool halfDay,
        CancellationToken ct = default
    )
    {
        var pattern = await GetEmployeePatternAsync(employeeId, ct);
        var workingDays = await CountWorkingDaysAsync(pattern, start, end, ct);

        if (workingDays <= 0)
            return 0m;

        if (halfDay)
        {
            if (workingDays != 1)
                throw new InvalidOperationException(
                    Loc.T("A half-day leave must fall on one working day. Rest days and public holidays do not count as leave days.")
                );
            return 0.5m;
        }

        return workingDays;
    }

    /// <summary>
    /// Days of salary to deduct for one unpaid-leave application inside a pay period.
    /// Every working day of the leave counts as 1. A rest day or holiday counts only when it is
    /// sandwiched between working leave days (leave on both sides), at the shift's
    /// RestDayDeductionDays / HolidayDeductionDays. A date that is both a rest day and a holiday
    /// is treated as a rest day. Only dates inside the pay period are counted, so a sandwich that
    /// straddles two periods is split correctly between them.
    /// </summary>
    public async Task<decimal> CountDeductibleLeaveDaysAsync(
        WorkPattern pattern,
        DateTime leaveFrom,
        DateTime leaveTo,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken ct = default
    )
    {
        var firstDate = leaveFrom.Date;
        var lastDate = leaveTo.Date;
        if (firstDate > lastDate)
            return 0m;

        var holidays = await GetPatternHolidaysAsync(pattern, firstDate, lastDate, ct);
        var dates = new List<(DateTime Date, char Kind)>(); // W = working, R = rest day, H = holiday
        for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
        {
            var kind =
                !pattern.IsWorkingWeekday(date.DayOfWeek) ? 'R'
                : holidays.Contains(date) ? 'H'
                : 'W';
            dates.Add((date, kind));
        }

        var first = dates.FindIndex(x => x.Kind == 'W');
        var last = dates.FindLastIndex(x => x.Kind == 'W');
        if (first < 0)
            return 0m;

        decimal total = 0m;
        for (var i = first; i <= last; i++)
        {
            var (date, kind) = dates[i];
            if (date < periodStart.Date || date > periodEnd.Date)
                continue;
            total += kind switch
            {
                'W' => 1m,
                'R' => pattern.RestDayDeductionDays,
                _ => pattern.HolidayDeductionDays,
            };
        }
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
                    Loc.T("A half-day leave must fall on one working day. Weekends and public holidays do not count as leave days.")
                );

            return 0.5m;
        }

        return workingDays;
    }
}
