using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>The basic salary in force for an employee, as payroll uses it.</summary>
public sealed record EffectiveSalary(
    long EmployeeId,
    decimal BasicSalary,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo
);

/// <summary>
/// The one place payroll reads an employee's basic salary from: the salary history
/// (employee_salary_history). It holds the salary entered when the employee is created and is what
/// Employee List shows, so payroll, payslips, overtime rates and the employee profile cannot disagree.
/// The old dbo.EmployeeSalary table is retired (see Database/121_RetireEmployeeSalaryTable.sql).
/// </summary>
public static class EmployeeSalaryLookup
{
    /// <summary>The salary in force for any part of the period; the latest start date wins.</summary>
    public static async Task<EffectiveSalary?> GetEffectiveAsync(
        HrmsDbContext db,
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken ct = default
    )
    {
        var from = DateOnly.FromDateTime(periodStart);
        var to = DateOnly.FromDateTime(periodEnd);

        return await db.Set<EmployeeSalaryHistory>()
            .AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId
                && x.BasicSalary > 0
                && x.EffectiveFrom <= to
                && (x.EffectiveTo == null || x.EffectiveTo >= from)
            )
            .OrderByDescending(x => x.EffectiveFrom)
            .Select(x => new EffectiveSalary(
                x.EmployeeId,
                x.BasicSalary,
                x.EffectiveFrom,
                x.EffectiveTo
            ))
            .FirstOrDefaultAsync(ct);
    }
}
