using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class ShiftScheduleService
{
    private readonly HrmsDbContext _context;

    public ShiftScheduleService(HrmsDbContext context)
    {
        _context = context;
    }

    public sealed record ResolvedShift(
        string Name,
        TimeOnly? StartTime,
        TimeOnly? EndTime,
        int BreakMinutes
    );

    public sealed record ResolvedShiftDay(
        DateOnly WorkDate,
        bool IsWorkingDay,
        string Source,
        IReadOnlyList<ResolvedShift> Shifts
    );

    public async Task<ResolvedShiftDay> ResolveForEmployeeAsync(
        long companyId,
        long employeeId,
        DateOnly workDate,
        CancellationToken cancellationToken = default
    )
    {
        var employee = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.Id == employeeId)
            .Select(e => new { e.BranchId, e.DepartmentId })
            .SingleOrDefaultAsync(cancellationToken);

        if (employee == null)
        {
            throw new InvalidOperationException(
                "The employee was not found in the selected company."
            );
        }

        int dayOfWeek = (int)workDate.DayOfWeek;

        // 1. Explicit dated roster entry.
        var roster = await _context
            .ShiftRosterEntries.AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.CompanyId == companyId
                    && x.EmployeeId == employeeId
                    && x.WorkDate == workDate,
                cancellationToken
            );

        if (roster != null)
        {
            if (roster.IsRestDay)
            {
                return RestDay(workDate, "Roster");
            }

            if (roster.StartTime == null || roster.EndTime == null)
            {
                throw new InvalidOperationException(
                    $"The roster shift for employee {employeeId} "
                        + $"on {workDate:yyyy-MM-dd} has no start or end time."
                );
            }

            return new ResolvedShiftDay(
                workDate,
                true,
                "Roster",
                new[]
                {
                    new ResolvedShift(
                        roster.ShiftName ?? "Roster Shift",
                        roster.StartTime,
                        roster.EndTime,
                        roster.BreakMinutes
                    ),
                }
            );
        }
        // 2. Employee-specific weekly assignment.
        var employeeAssignments = await _context
            .ShiftAssignments.AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId
                && x.EmployeeId == employeeId
                && x.IsActive
                && x.DayOfWeek == dayOfWeek
                && x.EffectiveFrom <= workDate
                && (x.EffectiveTo == null || x.EffectiveTo >= workDate)
                && (x.BranchId == null || x.BranchId == employee.BranchId)
            )
            .OrderByDescending(x => x.BranchId != null)
            .ThenByDescending(x => x.EffectiveFrom)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

        if (employeeAssignments.Count > 0)
        {
            return FromAssignments(workDate, employeeAssignments, "Employee");
        }

        // 3. Department-specific weekly assignment.
        if (employee.DepartmentId > 0)
        {
            var departmentAssignments = await _context
                .ShiftAssignments.AsNoTracking()
                .Where(x =>
                    x.CompanyId == companyId
                    && (x.BranchId == null || x.BranchId == employee.BranchId)
                    && x.DepartmentId == employee.DepartmentId
                    && x.EmployeeId == null
                    && x.IsActive
                    && x.DayOfWeek == dayOfWeek
                    && x.EffectiveFrom <= workDate
                    && (x.EffectiveTo == null || x.EffectiveTo >= workDate)
                )
                .OrderByDescending(x => x.BranchId != null)
                .ThenByDescending(x => x.EffectiveFrom)
                .ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);

            if (departmentAssignments.Count > 0)
            {
                return FromAssignments(workDate, departmentAssignments, "Department");
            }
        }

        // 4. Branch weekly schedule, if the branch has one.
        // Check BOTH CompanyShifts and CompanyWorkingDays.
        // If either table has branch-specific records, use the branch schedule.

        bool hasBranchShifts = false;
        bool hasBranchWorkingDays = false;

        if (employee.BranchId > 0)
        {
            hasBranchShifts = await _context
                .CompanyShifts.AsNoTracking()
                .AnyAsync(
                    x => x.CompanyId == companyId && x.BranchId == employee.BranchId,
                    cancellationToken
                );

            hasBranchWorkingDays = await _context
                .CompanyWorkingDays.AsNoTracking()
                .AnyAsync(
                    x => x.CompanyId == companyId && x.BranchId == employee.BranchId,
                    cancellationToken
                );
        }

        bool useBranchSchedule = employee.BranchId > 0 && (hasBranchShifts || hasBranchWorkingDays);

        long? scheduleBranchId = useBranchSchedule ? employee.BranchId : null;

        DayOfWeek scheduleDayOfWeek = workDate.DayOfWeek;

        var shifts = await _context
            .CompanyShifts.AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId
                && x.BranchId == scheduleBranchId
                && x.DayOfWeek == scheduleDayOfWeek
            )
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

        // Load the working-day record from the same schedule scope.
        var workingDay = await _context
            .CompanyWorkingDays.AsNoTracking()
            .SingleOrDefaultAsync(
                x =>
                    x.CompanyId == companyId
                    && x.BranchId == scheduleBranchId
                    && x.DayOfWeek == scheduleDayOfWeek,
                cancellationToken
            );

        bool isWorkingDay = workingDay?.IsWorkingDay ?? shifts.Count > 0;

        string source = useBranchSchedule ? "Branch" : "Company";

        if (!isWorkingDay)
        {
            return RestDay(workDate, source);
        }

        return new ResolvedShiftDay(
            workDate,
            true,
            source,
            shifts
                .Select(x => new ResolvedShift(x.Name, x.StartTime, x.EndTime, x.BreakMinutes))
                .ToList()
        );
    }

    private static ResolvedShiftDay FromAssignments(
        DateOnly workDate,
        IReadOnlyList<ShiftAssignment> assignments,
        string source
    )
    {
        if (assignments.Any(x => !x.IsWorkingDay))
        {
            if (assignments.Any(x => x.IsWorkingDay))
            {
                throw new InvalidOperationException(
                    $"Conflicting working-day and rest-day "
                        + $"assignments exist for {workDate:yyyy-MM-dd}."
                );
            }

            return RestDay(workDate, source);
        }

        var shifts = assignments
            .Select(x =>
            {
                if (x.StartTime == null || x.EndTime == null)
                {
                    throw new InvalidOperationException(
                        $"Assignment '{x.Name}' requires a start and end time."
                    );
                }

                return new ResolvedShift(x.Name, x.StartTime, x.EndTime, x.BreakMinutes);
            })
            .ToList();

        return new ResolvedShiftDay(workDate, true, source, shifts);
    }

    private static ResolvedShiftDay RestDay(DateOnly workDate, string source)
    {
        return new ResolvedShiftDay(workDate, false, source, Array.Empty<ResolvedShift>());
    }

    public static double CalculateShiftHours(ResolvedShift shift)
    {
        if (shift.StartTime == null || shift.EndTime == null)
        {
            return 0;
        }

        var start = shift.StartTime.Value;
        var end = shift.EndTime.Value;

        double minutes = (end.ToTimeSpan() - start.ToTimeSpan()).TotalMinutes;

        // For example, 19:00 to 07:00 is a 12-hour shift.
        if (minutes < 0)
        {
            minutes += 24 * 60;
        }

        minutes -= shift.BreakMinutes;

        if (minutes < 0)
        {
            throw new InvalidOperationException("Break duration cannot exceed shift duration.");
        }

        return minutes / 60.0;
    }
}
