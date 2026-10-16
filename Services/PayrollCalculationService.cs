using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Pages.Payroll.StatutoryPayments;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class PayrollCalculationResult
{
    public decimal BasicSalary { get; init; }
    public decimal Allowance { get; init; }
    public decimal Overtime { get; init; }
    public decimal Bonus { get; init; }
    public decimal UnpaidLeaveDays { get; init; }
    public decimal UnpaidLeaveDeduction { get; init; }
    public decimal GrossSalary { get; init; }
    public decimal EpfEmployee { get; init; }
    public decimal SocsoEmployee { get; init; }
    public decimal EisEmployee { get; init; }
    public decimal Pcb { get; init; }
    public decimal OtherDeductions { get; init; }
    public decimal TotalDeductions { get; init; }
    public decimal NetSalary { get; init; }
    public decimal EpfEmployer { get; init; }
    public decimal SocsoEmployer { get; init; }
    public decimal EisEmployer { get; init; }
    public decimal TotalEmployerContribution { get; init; }
}

/// <summary>
/// Single source of truth for payroll calculation.
/// Company policy/rates come from PayrollSetup; statutory calculators remain
/// separate and are called from here.
/// </summary>
public sealed class PayrollCalculationService
{
    private readonly HrmsDbContext _context;
    private readonly EpfCalculator _epf = new();
    private readonly SocsoCalculator _socso = new();
    private readonly EisCalculator _eis = new();
    private readonly PcbCalculator _pcb = new();
    private readonly WorkingCalendarService _workingCalendar;

    public PayrollCalculationService(HrmsDbContext context, WorkingCalendarService workingCalendar)
    {
        _context = context;
        _workingCalendar = workingCalendar;
    }

    public async Task<PayrollCalculationResult> CalculateAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken = default
    )
    {
        // ============================================================
        // GET EFFECTIVE EMPLOYEE SALARY
        // ============================================================

        var salary = await GetEffectiveSalaryAsync(
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );

        if (salary == null)
        {
            throw new InvalidOperationException(
                $"Employee {employeeId} does not have a valid salary record "
                    + $"effective for {periodStart:yyyy-MM}."
            );
        }

        // ============================================================
        // ALLOWANCES
        // ============================================================

        var allowances = await _context
            .EmployeeAllowance.Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .ToListAsync(cancellationToken);

        var allowanceTotal = 0m;
        foreach (var allowance in allowances)
        {
            allowanceTotal += await CalculateAllowanceAsync(
                allowance,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
        }

        var deductions = await _context
            .EmployeeDeduction.Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .ToListAsync(cancellationToken);

        var otherDeductions = 0m;
        foreach (var deduction in deductions)
        {
            otherDeductions += await CalculateRecurringAmountAsync(
                deduction.Amount,
                deduction.Frequency,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
        }

        var overtimeClaims = await _context
            .EmployeeOvertimePay.Where(x =>
                x.EmployeeID == employeeId
                && x.Status == "Approved"
                && x.PayrollRunID == null
                && x.OvertimeDate >= periodStart
                && x.OvertimeDate <= periodEnd
            )
            .ToListAsync(cancellationToken);

        // Recalculate OT from the current PayrollSetup so an old claim cannot
        // silently retain a superseded company multiplier.
        var hourlyRate = await CalculateHourlyRateAsync(
            employeeId,
            salary.BasicSalary,
            setup,
            periodStart,
            periodEnd,
            cancellationToken
        );
        decimal overtimeTotal = 0m;
        foreach (var claim in overtimeClaims)
        {
            var multiplier = GetOtMultiplier(claim.OvertimeType, setup);
            claim.HourlyRate = RoundMoney(hourlyRate);
            claim.RateMultiplier = multiplier;
            claim.Amount = RoundMoney(hourlyRate * claim.Hours * multiplier);
            overtimeTotal += claim.Amount;
        }

        var unpaidLeaveDays = await GetApprovedUnpaidLeaveDaysAsync(
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );

        var unpaidLeaveDeduction = await CalculateUnpaidLeaveDeductionAsync(
            employeeId,
            salary.BasicSalary,
            unpaidLeaveDays,
            periodStart,
            periodEnd,
            setup,
            cancellationToken
        );

        // Unpaid leave reduces the current month's payable wage. OT and
        // allowances are then added as earnings for the period.
        var grossSalary = RoundMoney(salary.BasicSalary + allowanceTotal + overtimeTotal);

        var epfWage =
            setup.OtEpfApplicable == false
                ? Math.Max(0m, grossSalary - overtimeTotal)
                : grossSalary;

        var epfSetting = await _context
            .EmployeeEpfSettings.AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
        var epf = _epf.Calculate(
            epfWage,
            epfSetting?.IsMalaysianOrPr ?? true,
            epfSetting?.AgeUnder60 ?? true,
            setup,
            epfSetting
        );
        var socso = _socso.Calculate(grossSalary, setup);
        var eis = _eis.Calculate(grossSalary, setup);

        // PCB receives the configured taxable gross amount and employee EPF.
        var pcbGross =
            setup.OtPcbApplicable == false
                ? Math.Max(0m, grossSalary - overtimeTotal)
                : grossSalary;

        var pcb = _pcb.Calculate(pcbGross, epf.Employee, setup);

        var totalDeductions = RoundMoney(
            epf.Employee
                + socso.Employee
                + eis.Employee
                + pcb
                + otherDeductions
                + unpaidLeaveDeduction
        );

        var netSalary = RoundMoney(grossSalary - totalDeductions);

        var totalEmployer = RoundMoney(epf.Employer + socso.Employer + eis.Employer);

        return new PayrollCalculationResult
        {
            BasicSalary = RoundMoney(salary.BasicSalary),
            Allowance = RoundMoney(allowanceTotal),
            Overtime = RoundMoney(overtimeTotal),
            Bonus = 0m,
            UnpaidLeaveDays = unpaidLeaveDays,
            UnpaidLeaveDeduction = RoundMoney(unpaidLeaveDeduction),
            GrossSalary = grossSalary,
            EpfEmployee = RoundMoney(epf.Employee),
            SocsoEmployee = RoundMoney(socso.Employee),
            EisEmployee = RoundMoney(eis.Employee),
            Pcb = RoundMoney(pcb),
            OtherDeductions = RoundMoney(otherDeductions),
            TotalDeductions = totalDeductions,
            NetSalary = RoundMoney(netSalary),
            EpfEmployer = RoundMoney(epf.Employer),
            SocsoEmployer = RoundMoney(socso.Employer),
            EisEmployer = RoundMoney(eis.Employer),
            TotalEmployerContribution = totalEmployer,
        };
    }

    private async Task<decimal> CalculateAllowanceAsync(
        EmployeeAllowance allowance,
        long employeeId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken
    )
    {
        if (allowance.Frequency.Trim().Equals("daily", StringComparison.OrdinalIgnoreCase))
        {
            var companyId = await _context
                .Employees.Where(x => x.Id == employeeId)
                .Select(x => (long?)x.CompanyId)
                .FirstOrDefaultAsync(cancellationToken);

            if (!companyId.HasValue)
                return 0m;

            var workingDays = await _workingCalendar.CountEmployeeWorkingDaysAsync(
                companyId.Value,
                employeeId,
                start,
                end,
                cancellationToken
            );

            return allowance.Amount * workingDays;
        }

        if (
            allowance.Frequency.Trim().Equals("one-time", StringComparison.OrdinalIgnoreCase)
            || allowance.Frequency.Trim().Equals("onetime", StringComparison.OrdinalIgnoreCase)
        )
        {
            return
                allowance.EffectiveFrom.Date >= start.Date
                && allowance.EffectiveFrom.Date <= end.Date
                ? allowance.Amount
                : 0m;
        }

        return allowance.Amount;
    }

    private async Task<decimal> CalculateRecurringAmountAsync(
        decimal amount,
        string frequency,
        long employeeId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken
    )
    {
        if (frequency.Trim().Equals("daily", StringComparison.OrdinalIgnoreCase))
        {
            var companyId = await _context
                .Employees.Where(x => x.Id == employeeId)
                .Select(x => (long?)x.CompanyId)
                .FirstOrDefaultAsync(cancellationToken);

            if (!companyId.HasValue)
                return 0m;

            var workingDays = await _workingCalendar.CountEmployeeWorkingDaysAsync(
                companyId.Value,
                employeeId,
                start,
                end,
                cancellationToken
            );

            return amount * workingDays;
        }

        return
            frequency.Trim().Equals("one-time", StringComparison.OrdinalIgnoreCase)
            || frequency.Trim().Equals("onetime", StringComparison.OrdinalIgnoreCase)
            ? amount
            : amount;
    }

    private async Task<decimal> CalculateHourlyRateAsync(
        long employeeId,
        decimal basicSalary,
        PayrollSetup setup,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken
    )
    {
        decimal days;

        if (setup.OrdinaryRateBasis == "CalendarDays")
        {
            days = DateTime.DaysInMonth(periodStart.Year, periodStart.Month);
        }
        else if (setup.OrdinaryRateBasis == "Fixed")
        {
            days = setup.OrdinaryRateFixedDays.GetValueOrDefault(26);
        }
        else
        {
            var companyId = await _context
                .Employees.Where(x => x.Id == employeeId)
                .Select(x => (long?)x.CompanyId)
                .FirstOrDefaultAsync(cancellationToken);

            days = companyId.HasValue
                ? await _workingCalendar.CountEmployeeWorkingDaysAsync(
                    companyId.Value,
                    employeeId,
                    periodStart,
                    periodEnd,
                    cancellationToken
                )
                : setup.WorkingDaysPerMonth;
        }
        if (days <= 0)
            days = 26m;

        var hours =
            setup.WorkingHoursPerDay > 0
                ? setup.WorkingHoursPerDay
                : setup.NormalHoursPerDay.GetValueOrDefault(8);

        return basicSalary / days / hours;
    }

    private static decimal GetOtMultiplier(string? overtimeType, PayrollSetup setup)
    {
        return overtimeType switch
        {
            "Normal" => setup.OtRateNormalDay ?? 1.50m,
            "Rest Day" => setup.OtRateRestDay ?? 2.00m,
            "Public Holiday" => setup.OtRatePublicHoliday ?? 3.00m,
            _ => setup.OtRateNormalDay ?? 1.50m,
        };
    }

    private async Task<decimal> GetApprovedUnpaidLeaveDaysAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken
    )
    {
        var employee = await _context
            .Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == employeeId, cancellationToken);

        if (employee == null)
            return 0m;

        var userIds = await _context
            .Users.Where(x => x.EmployeeId == employeeId)
            .Select(x => x.Id.ToString())
            .ToListAsync(cancellationToken);

        if (userIds.Count == 0)
            return 0m;

        var applications = await _context
            .LeaveApplications.Where(x =>
                userIds.Contains(x.UserId)
                && x.Status == "Approved"
                && x.FromDate <= periodEnd
                && x.ToDate >= periodStart
            )
            .ToListAsync(cancellationToken);

        if (applications.Count == 0)
            return 0m;

        var unpaidTypeNames = await _context
            .LeaveTypes.Where(x => !x.IsPaid)
            .Select(x => x.Name)
            .ToListAsync(cancellationToken);

        decimal total = 0m;

        foreach (var application in applications.Where(x => unpaidTypeNames.Contains(x.LeaveType)))
        {
            var overlapStart =
                application.FromDate.Date < periodStart.Date
                    ? periodStart.Date
                    : application.FromDate.Date;
            var overlapEnd =
                application.ToDate.Date > periodEnd.Date ? periodEnd.Date : application.ToDate.Date;

            if (overlapStart > overlapEnd)
                continue;

            var workingDays = await _workingCalendar.CountEmployeeWorkingDaysAsync(
                employee.CompanyId,
                employeeId,
                overlapStart,
                overlapEnd,
                cancellationToken
            );

            if (workingDays <= 0)
                continue;

            // LeaveApplication.Days is already expressed in working days.
            // For a partial-period payroll, scale only when the application
            // crosses the payroll boundary; full-period applications use the
            // stored working-day total.
            if (overlapStart == application.FromDate.Date && overlapEnd == application.ToDate.Date)
            {
                total += application.Days;
            }
            else
            {
                var fullWorkingDays = await _workingCalendar.CountEmployeeWorkingDaysAsync(
                    employee.CompanyId,
                    employeeId,
                    application.FromDate.Date,
                    application.ToDate.Date,
                    cancellationToken
                );

                if (fullWorkingDays > 0)
                    total += application.Days * workingDays / fullWorkingDays;
            }
        }

        return Math.Round(total, 2, MidpointRounding.AwayFromZero);
    }

    private async Task<decimal> CalculateUnpaidLeaveDeductionAsync(
        long employeeId,
        decimal monthlySalary,
        decimal unpaidLeaveDays,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken
    )
    {
        if (monthlySalary <= 0 || unpaidLeaveDays <= 0)
            return 0m;

        decimal divisor;

        switch (setup.UnpaidLeaveBasis)
        {
            case "StatutoryIncompleteMonth":
            case "CalendarDays":
                // Employment Act 1955 s.18A: monthly wages / number of days
                // in the wage period. For a monthly wage period this is the
                // calendar-day count of the month.
                divisor = (periodEnd.Date - periodStart.Date).Days + 1;
                break;

            case "Fixed":
                divisor = setup.UnpaidLeaveFixedDays.GetValueOrDefault(26);
                break;

            case "WorkingDays":
                var companyId = await _context
                    .Employees.Where(x => x.Id == employeeId)
                    .Select(x => (long?)x.CompanyId)
                    .FirstOrDefaultAsync(cancellationToken);

                divisor = companyId.HasValue
                    ? await _workingCalendar.CountEmployeeWorkingDaysAsync(
                        companyId.Value,
                        employeeId,
                        periodStart,
                        periodEnd,
                        cancellationToken
                    )
                    : setup.WorkingDaysPerMonth;
                break;
            default:
                divisor = (periodEnd.Date - periodStart.Date).Days + 1;
                break;
        }

        if (divisor <= 0)
            return 0m;

        return RoundMoney(monthlySalary / divisor * unpaidLeaveDays);
    }

    private async Task<EmployeeSalary?> GetEffectiveSalaryAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken
    )
    {
        return await _context
            .EmployeeSalary.AsNoTracking()
            .Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.BasicSalary > 0
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static int CountWeekdays(DateTime start, DateTime end)
    {
        var count = 0;
        for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
        {
            if (date.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday)
                count++;
        }

        return count;
    }

    private static decimal RoundMoney(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
