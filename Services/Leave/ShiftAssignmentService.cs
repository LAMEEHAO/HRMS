using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record ShiftAssignmentResult(bool Success, string Message);

/// <summary>
/// Gives an individual employee one of the company's general shifts (a shift that is assigned
/// neither to a department nor to a specific employee) from the Employee List, or takes it
/// away again. Shifts created for a department or a specific employee are managed in Shift setup.
/// </summary>
public sealed class ShiftAssignmentService
{
    private readonly HrmsDbContext _context;
    private readonly IHrmsAuditWriter _audit;

    public ShiftAssignmentService(HrmsDbContext context, IHrmsAuditWriter audit)
    {
        _context = context;
        _audit = audit;
    }

    /// <summary>Active shifts of the company that can be given to an employee from the list.</summary>
    public async Task<List<DepartmentShift>> GetAssignableShiftsAsync(
        long companyId,
        CancellationToken ct = default
    ) =>
        await _context
            .DepartmentShifts.AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId
                && x.IsActive
                && x.AssignmentType == ShiftAssignmentType.None
            )
            .OrderBy(x => x.Name)
            .ToListAsync(ct);

    public sealed record EmployeeShiftInfo(long ShiftId, string Name, string AssignmentType);

    /// <summary>The employee-level shift of each employee that has one (active shifts only).</summary>
    public async Task<Dictionary<long, EmployeeShiftInfo>> GetEmployeeShiftsAsync(
        long companyId,
        IReadOnlyCollection<long> employeeIds,
        CancellationToken ct = default
    )
    {
        if (employeeIds.Count == 0)
            return new Dictionary<long, EmployeeShiftInfo>();

        var rows = await (
            from assignment in _context.DepartmentShiftEmployees.AsNoTracking()
            join shift in _context.DepartmentShifts.AsNoTracking()
                on assignment.ShiftId equals shift.Id
            where
                assignment.CompanyId == companyId
                && shift.IsActive
                && employeeIds.Contains(assignment.EmployeeId)
            select new
            {
                assignment.EmployeeId,
                shift.Id,
                shift.Name,
                shift.AssignmentType,
            }
        ).ToListAsync(ct);

        return rows.ToDictionary(
            x => x.EmployeeId,
            x => new EmployeeShiftInfo(x.Id, x.Name, x.AssignmentType)
        );
    }

    public async Task<ShiftAssignmentResult> AssignAsync(
        long companyId,
        long employeeId,
        long shiftId,
        CancellationToken ct = default
    )
    {
        var employee = await _context
            .Employees.AsNoTracking()
            .Where(x => x.Id == employeeId && x.CompanyId == companyId && x.DeletedAt == null)
            .Select(x => new { x.Id, x.FullName })
            .FirstOrDefaultAsync(ct);
        if (employee == null)
            return new(false, Loc.T("Employee not found in the current company."));

        var shift = await _context.DepartmentShifts.FirstOrDefaultAsync(
            x => x.Id == shiftId && x.CompanyId == companyId,
            ct
        );
        if (shift == null || !shift.IsActive)
            return new(false, Loc.T("Shift not found or no longer active."));
        if (shift.AssignmentType != ShiftAssignmentType.None)
            return new(
                false,
                Loc.T("Only shifts that are not assigned to a department or a specific employee can be assigned here.")
            );

        var existing = await (
            from assignment in _context.DepartmentShiftEmployees
            join s in _context.DepartmentShifts on assignment.ShiftId equals s.Id
            where assignment.CompanyId == companyId && assignment.EmployeeId == employeeId
            select new { Assignment = assignment, Shift = s }
        ).FirstOrDefaultAsync(ct);

        string? previousName = null;
        if (existing != null)
        {
            if (
                existing.Shift.IsActive
                && existing.Shift.AssignmentType == ShiftAssignmentType.Employee
            )
                return new(
                    false,
                    Loc.T("{0} has a dedicated shift ('{1}'). Change it in Shift setup.", employee.FullName, existing.Shift.Name)
                );
            if (existing.Shift.Id == shiftId)
                return new(true, Loc.T("{0} is already on '{1}'.", employee.FullName, shift.Name));

            previousName = existing.Shift.Name;
            _context.DepartmentShiftEmployees.Remove(existing.Assignment);
            await _context.SaveChangesAsync(ct); // free the unique (company, employee) slot first
        }

        _context.DepartmentShiftEmployees.Add(
            new DepartmentShiftEmployee
            {
                ShiftId = shift.Id,
                CompanyId = companyId,
                EmployeeId = employeeId,
            }
        );

        _audit.RecordChanges(
            "DepartmentShift",
            AuditAction.Update,
            shift.Id,
            $"Assigned shift '{shift.Name}' to {employee.FullName}",
            "Department Shift",
            // Fixed field names (the employee's name is a value, not part of the field name) so the
            // audit page can show these changes.
            new List<AuditChange>
            {
                new() { Field = "Employee", NewValue = employee.FullName },
                new()
                {
                    Field = "Shift",
                    OldValue = previousName,
                    NewValue = shift.Name,
                },
            }
        );
        await _context.SaveChangesAsync(ct);
        return new(true, Loc.T("{0} now follows the shift '{1}'.", employee.FullName, shift.Name));
    }

    public async Task<ShiftAssignmentResult> UnassignAsync(
        long companyId,
        long employeeId,
        CancellationToken ct = default
    )
    {
        var employee = await _context
            .Employees.AsNoTracking()
            .Where(x => x.Id == employeeId && x.CompanyId == companyId && x.DeletedAt == null)
            .Select(x => new { x.Id, x.FullName })
            .FirstOrDefaultAsync(ct);
        if (employee == null)
            return new(false, Loc.T("Employee not found in the current company."));

        var existing = await (
            from assignment in _context.DepartmentShiftEmployees
            join s in _context.DepartmentShifts on assignment.ShiftId equals s.Id
            where assignment.CompanyId == companyId && assignment.EmployeeId == employeeId
            select new { Assignment = assignment, Shift = s }
        ).FirstOrDefaultAsync(ct);

        if (existing == null)
            return new(true, Loc.T("{0} has no assigned shift.", employee.FullName));
        if (existing.Shift.AssignmentType == ShiftAssignmentType.Employee)
            return new(
                false,
                Loc.T("'{0}' is a dedicated shift for this employee. Change it in Shift setup.", existing.Shift.Name)
            );

        _context.DepartmentShiftEmployees.Remove(existing.Assignment);
        _audit.RecordChanges(
            "DepartmentShift",
            AuditAction.Update,
            existing.Shift.Id,
            $"Removed shift '{existing.Shift.Name}' from {employee.FullName}",
            "Department Shift",
            new List<AuditChange>
            {
                new() { Field = "Employee", OldValue = employee.FullName },
                new()
                {
                    Field = "Shift",
                    OldValue = existing.Shift.Name,
                    NewValue = null,
                },
            }
        );
        await _context.SaveChangesAsync(ct);
        return new(
            true,
            Loc.T("{0} no longer has an assigned shift and follows the department or company calendar.", employee.FullName)
        );
    }
}
