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

    /// <param name="payrollRunId">
    /// The run being (re)calculated, when it already exists. Approved overtime and bonuses are
    /// locked to a run when it is created, so a refresh of that run must still see its own items.
    /// </param>
    public async Task<PayrollCalculationResult> CalculateAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken = default,
        int? payrollRunId = null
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
        var nonTaxableAllowanceTotal = 0m;
        foreach (var allowance in allowances)
        {
            var allowanceAmount = await CalculateAllowanceAsync(
                allowance,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            allowanceTotal += allowanceAmount;

            // Not taxable: counts as pay, but is left out of the PCB base.
            if (!allowance.IsTaxable)
                nonTaxableAllowanceTotal += allowanceAmount;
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
                deduction.EffectiveFrom,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
        }

        // ============================================================
        // APPROVED OVERTIME
        // Payable once: not yet locked to a run, or locked to THIS run (refresh). Claims dated up to
        // the end of the period are included, so overtime that was approved after its own month's
        // payroll was already prepared is paid in the next run instead of being lost.
        // ============================================================

        var overtimeClaims = await _context
            .EmployeeOvertimePay.Where(x =>
                x.EmployeeID == employeeId
                && x.Status == "Approved"
                && (x.PayrollRunID == null || x.PayrollRunID == payrollRunId)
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
            // Overtime worked in an earlier month is paid as back-pay at the amount worked out when
            // it was claimed (that month's salary). Only this period's claims use this period's rate.
            if (claim.OvertimeDate.Date >= periodStart.Date)
            {
                var multiplier = GetOtMultiplier(claim.OvertimeType, setup);
                claim.HourlyRate = RoundMoney(hourlyRate);
                claim.RateMultiplier = multiplier;
                claim.Amount = RoundMoney(hourlyRate * claim.Hours * multiplier);
            }

            overtimeTotal += claim.Amount;
        }

        // ============================================================
        // APPROVED BONUSES
        // Same rule as overtime: payable once, for this pay period or an earlier one not yet paid.
        // ============================================================

        var payPeriodKey = periodStart.ToString("yyyy-MM");
        var bonuses = await _context
            .EmployeeBonuses.AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId
                && x.Status == "Approved"
                && (x.PayrollRunID == null || x.PayrollRunID == payrollRunId)
                && string.Compare(x.PayPeriod, payPeriodKey) <= 0
            )
            .ToListAsync(cancellationToken);
        var bonusTotal = RoundMoney(bonuses.Sum(x => x.Amount));

        var unpaidLeave = await CalculateUnpaidLeaveAsync(
            employeeId,
            salary.BasicSalary,
            periodStart,
            periodEnd,
            setup,
            cancellationToken
        );
        var unpaidLeaveDays = unpaidLeave.Days;
        var unpaidLeaveDeduction = unpaidLeave.Amount;

        // Gross pay for the period: unpaid leave is shown as a deduction, not taken off here.
        var regularEarnings = salary.BasicSalary + allowanceTotal + overtimeTotal;
        var grossSalary = RoundMoney(regularEarnings + bonusTotal);

        // Statutory contributions and tax are worked out on the pay the employee is actually
        // entitled to for the month, so unpaid leave lowers the base (EPF / SOCSO / EIS / PCB are
        // not charged on wages that were not earned).
        var payableRegular = Math.Max(0m, regularEarnings - unpaidLeaveDeduction);
        var payableGross = payableRegular + bonusTotal;

        var epfSetting = await _context
            .EmployeeEpfSettings.AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);
        var isMalaysianOrPr = epfSetting?.IsMalaysianOrPr ?? true;
        var ageUnder60 = epfSetting?.AgeUnder60 ?? true;

        var epfWageRegular = Math.Max(
            0m,
            payableRegular - (setup.OtEpfApplicable == false ? overtimeTotal : 0m)
        );
        var epf = _epf.Calculate(
            epfWageRegular + bonusTotal,
            isMalaysianOrPr,
            ageUnder60,
            setup,
            epfSetting
        );
        var socso = _socso.Calculate(payableGross, setup);
        var eis = _eis.Calculate(payableGross, setup);

        // PCB base: taxable pay only (non-taxable allowances and, when configured, OT are left out).
        var pcbRegularBase = Math.Max(
            0m,
            payableRegular
                - nonTaxableAllowanceTotal
                - (setup.OtPcbApplicable == false ? overtimeTotal : 0m)
        );

        decimal pcb;
        if (bonusTotal > 0m)
        {
            // A bonus is additional remuneration. Feeding it into the monthly figure would be
            // annualised x12 and over-tax the month, so tax it separately: monthly PCB on regular
            // pay, plus the extra annual tax the bonus itself causes.
            var epfRegular = _epf.Calculate(
                epfWageRegular,
                isMalaysianOrPr,
                ageUnder60,
                setup,
                epfSetting
            );
            var regularPcb = _pcb.Calculate(pcbRegularBase, epfRegular.Employee, setup);
            var pcbWithBonus = _pcb.Calculate(
                pcbRegularBase + bonusTotal / 12m,
                epf.Employee,
                setup
            );
            pcb = regularPcb + Math.Max(0m, (pcbWithBonus - regularPcb) * 12m);
        }
        else
        {
            pcb = _pcb.Calculate(pcbRegularBase, epf.Employee, setup);
        }
        pcb = RoundMoney(pcb);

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
            Bonus = bonusTotal,
            UnpaidLeaveDays = unpaidLeaveDays,
            UnpaidLeaveDeduction = RoundMoney(unpaidLeaveDeduction),
            GrossSalary = grossSalary,
            EpfEmployee = RoundMoney(epf.Employee),
            SocsoEmployee = RoundMoney(socso.Employee),
            EisEmployee = RoundMoney(eis.Employee),
            Pcb = pcb,
            OtherDeductions = RoundMoney(otherDeductions),
            TotalDeductions = totalDeductions,
            NetSalary = RoundMoney(netSalary),
            EpfEmployer = RoundMoney(epf.Employer),
            SocsoEmployer = RoundMoney(socso.Employer),
            EisEmployer = RoundMoney(eis.Employer),
            TotalEmployerContribution = totalEmployer,
        };
    }

    /// <summary>
    /// Locks the approved overtime and bonuses that a payroll run has just paid to that run, so
    /// they can never be paid twice. Uses exactly the same selection as <see cref="CalculateAsync"/>.
    /// Adds changes to the context; the caller saves.
    /// </summary>
    public async Task LockApprovedItemsAsync(
        int payrollRunId,
        List<long> employeeIds,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken = default
    )
    {
        if (employeeIds.Count == 0)
            return;

        var overtime = await _context
            .EmployeeOvertimePay.Where(x =>
                employeeIds.Contains(x.EmployeeID)
                && x.Status == "Approved"
                && x.PayrollRunID == null
                && x.OvertimeDate <= periodEnd
            )
            .ToListAsync(cancellationToken);
        foreach (var claim in overtime)
            claim.PayrollRunID = payrollRunId;

        var payPeriodKey = periodStart.ToString("yyyy-MM");
        var bonuses = await _context
            .EmployeeBonuses.Where(x =>
                employeeIds.Contains(x.EmployeeId)
                && x.Status == "Approved"
                && x.PayrollRunID == null
                && string.Compare(x.PayPeriod, payPeriodKey) <= 0
            )
            .ToListAsync(cancellationToken);
        foreach (var bonus in bonuses)
            bonus.PayrollRunID = payrollRunId;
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
            var workingDays = await _workingCalendar.CountWorkingDaysForEmployeeAsync(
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
        DateTime effectiveFrom,
        long employeeId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken
    )
    {
        if (frequency.Trim().Equals("daily", StringComparison.OrdinalIgnoreCase))
        {
            var workingDays = await _workingCalendar.CountWorkingDaysForEmployeeAsync(
                employeeId,
                start,
                end,
                cancellationToken
            );

            return amount * workingDays;
        }

        // A one-time deduction is taken once, in the period it takes effect - the same rule as a
        // one-time allowance. Before this it was taken again every month while it stayed active.
        if (
            frequency.Trim().Equals("one-time", StringComparison.OrdinalIgnoreCase)
            || frequency.Trim().Equals("onetime", StringComparison.OrdinalIgnoreCase)
        )
        {
            return effectiveFrom.Date >= start.Date && effectiveFrom.Date <= end.Date ? amount : 0m;
        }

        return amount;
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
            days = await _workingCalendar.CountWorkingDaysForEmployeeAsync(
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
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

    private sealed record UnpaidLeaveResult(decimal Days, decimal Amount);

    /// <summary>
    /// Unpaid leave deduction. Each approved unpaid application is prorated by its own leave
    /// type's basis (working / fixed / calendar days, or the Payroll Setup default), and the
    /// number of days deducted follows the employee's department shift: rest days and holidays
    /// sandwiched inside the leave are deducted at the shift's configured factor.
    /// </summary>
    private async Task<UnpaidLeaveResult> CalculateUnpaidLeaveAsync(
        long employeeId,
        decimal monthlySalary,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken
    )
    {
        if (monthlySalary <= 0)
            return new UnpaidLeaveResult(0m, 0m);

        var employee = await _context
            .Employees.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == employeeId, cancellationToken);

        if (employee == null)
            return new UnpaidLeaveResult(0m, 0m);

        var userIds = await _context
            .Users.Where(x => x.EmployeeId == employeeId)
            .Select(x => x.Id.ToString())
            .ToListAsync(cancellationToken);

        if (userIds.Count == 0)
            return new UnpaidLeaveResult(0m, 0m);

        var applications = await _context
            .LeaveApplications.Where(x =>
                userIds.Contains(x.UserId)
                && x.Status == "Approved"
                && x.FromDate <= periodEnd
                && x.ToDate >= periodStart
            )
            .ToListAsync(cancellationToken);

        if (applications.Count == 0)
            return new UnpaidLeaveResult(0m, 0m);

        var unpaidTypes = (
            await _context
                .LeaveTypes.AsNoTracking()
                .Where(x => x.CompanyId == employee.CompanyId && !x.IsPaid)
                .ToListAsync(cancellationToken)
        )
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var pattern = await _workingCalendar.ResolveEmployeePatternAsync(
            employee.CompanyId,
            employee.Id,
            employee.DepartmentId,
            cancellationToken
        );

        // The divisor depends only on the basis, so work it out once per distinct basis.
        var divisors = new Dictionary<(string Basis, int? Fixed), decimal>();
        decimal totalDays = 0m;
        decimal totalAmount = 0m;

        foreach (var application in applications)
        {
            if (!unpaidTypes.TryGetValue(application.LeaveType, out var leaveType))
                continue;

            decimal days;
            if (application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase))
            {
                // A half day sits on a single working day, so it either falls in the period or not.
                var onDay = application.FromDate.Date;
                days = onDay >= periodStart.Date && onDay <= periodEnd.Date ? 0.5m : 0m;
            }
            else
            {
                days = await _workingCalendar.CountDeductibleLeaveDaysAsync(
                    pattern,
                    application.FromDate,
                    application.ToDate,
                    periodStart,
                    periodEnd,
                    cancellationToken
                );
            }

            if (days <= 0)
                continue;

            var basis = LeaveProrationBasis.Normalize(leaveType.ProrationBasis);
            var key = (basis, leaveType.ProrationFixedDays);
            if (!divisors.TryGetValue(key, out var divisor))
            {
                divisor = await ResolveUnpaidLeaveDivisorAsync(
                    basis,
                    leaveType.ProrationFixedDays,
                    pattern,
                    periodStart,
                    periodEnd,
                    setup,
                    cancellationToken
                );
                divisors[key] = divisor;
            }

            if (divisor <= 0)
                continue;

            totalDays += days;
            totalAmount += monthlySalary / divisor * days;
        }

        return new UnpaidLeaveResult(
            Math.Round(totalDays, 2, MidpointRounding.AwayFromZero),
            RoundMoney(totalAmount)
        );
    }

    private async Task<decimal> ResolveUnpaidLeaveDivisorAsync(
        string basis,
        int? leaveTypeFixedDays,
        WorkingCalendarService.WorkPattern pattern,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken
    )
    {
        var calendarDays = (periodEnd.Date - periodStart.Date).Days + 1;

        switch (basis)
        {
            case LeaveProrationBasis.CalendarDays:
                return calendarDays;

            case LeaveProrationBasis.FixedDays:
                return leaveTypeFixedDays is > 0 ? leaveTypeFixedDays.Value : 26;

            case LeaveProrationBasis.WorkingDays:
                return await _workingCalendar.CountWorkingDaysAsync(
                    pattern,
                    periodStart,
                    periodEnd,
                    cancellationToken
                );

            default:
                // Payroll default: follow Payroll Setup -> Unpaid leave basis.
                switch (setup.UnpaidLeaveBasis)
                {
                    case "Fixed":
                        return setup.UnpaidLeaveFixedDays.GetValueOrDefault(26);
                    case "WorkingDays":
                        return await _workingCalendar.CountWorkingDaysAsync(
                            pattern,
                            periodStart,
                            periodEnd,
                            cancellationToken
                        );
                    default:
                        // StatutoryIncompleteMonth / CalendarDays: Employment Act 1955 s.18A,
                        // monthly wages / days in the wage period.
                        return calendarDays;
                }
        }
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
