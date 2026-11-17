using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Pages.Payroll.StatutoryPayments;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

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
    public decimal TaxableAllowance { get; init; }
    public decimal NonTaxableAllowance { get; init; }
    public decimal TaxableDeductions { get; init; }
    public decimal NonTaxableDeductions { get; init; }
    public decimal TaxablePay { get; init; }
}

/// <summary>One allowance as it contributed to the pay period.</summary>
public sealed record AllowanceBreakdownLine(
    string Name,
    string Frequency,
    decimal Rate,
    decimal? Quantity,
    decimal Amount,
    bool IsTaxable
);

/// <summary>One recurring / one-time deduction as it contributed to the pay period.</summary>
public sealed record DeductionBreakdownLine(
    string Name,
    string Frequency,
    decimal Rate,
    decimal? Quantity,
    decimal Amount,
    string? Note = null,
    bool IsTaxable = false
);

/// <summary>One approved unpaid leave application and the salary it removed in the period.</summary>
public sealed record UnpaidLeaveBreakdownLine(
    string LeaveType,
    DateTime From,
    DateTime To,
    bool HalfDay,
    decimal Days,
    string BasisLabel,
    decimal Divisor,
    decimal DailyRate,
    decimal Amount
);

/// <summary>Explains how the allowance, other-deduction and unpaid-leave figures were reached.</summary>
public sealed class PayrollBreakdown
{
    public decimal MonthlySalary { get; init; }
    public IReadOnlyList<AllowanceBreakdownLine> Allowances { get; init; } = [];
    public IReadOnlyList<DeductionBreakdownLine> Deductions { get; init; } = [];
    public IReadOnlyList<UnpaidLeaveBreakdownLine> UnpaidLeave { get; init; } = [];
    public decimal AllowanceTotal { get; init; }
    public decimal DeductionTotal { get; init; }
    public decimal UnpaidLeaveDays { get; init; }
    public decimal UnpaidLeaveTotal { get; init; }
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
                Loc.T("Employee {0} does not have a valid salary record effective for {1}.", employeeId, periodStart.ToString("yyyy-MM"))
            );
        }

        // ============================================================
        // ALLOWANCES
        // ============================================================

        var allowances = await LoadActiveAllowancesAsync(
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );

        var allowanceTotal = 0m;
        var taxableRegularAllowance = 0m;
        var taxableAdditionalAllowance = 0m; // yearly / one-time: taxed like a bonus
        var nonTaxableAllowance = 0m;
        foreach (var allowance in allowances)
        {
            var amount = await CalculateAllowanceAsync(
                allowance,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            allowanceTotal += amount;

            if (!allowance.IsTaxable)
                nonTaxableAllowance += amount;
            else if (IsAdditionalRemuneration(allowance.Frequency))
                taxableAdditionalAllowance += amount;
            else
                taxableRegularAllowance += amount;
        }

        var deductions = await LoadActiveDeductionsAsync(
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );

        var otherDeductions = 0m;
        var taxableDeductions = 0m;
        var taxableRegularDeductions = 0m;
        foreach (var deduction in deductions)
        {
            var amount = await CalculateRecurringAmountAsync(
                deduction.Amount,
                deduction.Frequency,
                deduction.EffectiveFrom,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            otherDeductions += amount;

            if (deduction.IsTaxable)
            {
                taxableDeductions += amount;
                if (!IsAdditionalRemuneration(deduction.Frequency))
                    taxableRegularDeductions += amount;
            }
        }

        var tabungHaji = await CalculateTabungHajiAsync(
            employeeId,
            salary.BasicSalary,
            setup,
            periodStart,
            periodEnd,
            cancellationToken
        );
        otherDeductions += tabungHaji.Amount;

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
        var Age60Above = epfSetting?.Age60Above ?? true;

        var epfWageRegular = Math.Max(
            0m,
            payableRegular - (setup.OtEpfApplicable == false ? overtimeTotal : 0m)
        );
        var epf = _epf.Calculate(
            epfWageRegular + bonusTotal,
            isMalaysianOrPr,
            Age60Above,
            setup,
            epfSetting
        );
        var socso = _socso.Calculate(payableGross, setup);
        var eis = _eis.Calculate(payableGross, setup);

        // Extra pay that is taxed separately from the monthly figure.
        var additionalTaxable = bonusTotal + taxableAdditionalAllowance;

        // Regular monthly taxable pay: non-taxable allowances, yearly / one-time items and (when
        // configured) overtime are left out.
        var pcbRegularBase = Math.Max(
            0m,
            payableRegular
                - nonTaxableAllowance
                - taxableAdditionalAllowance
                - (setup.OtPcbApplicable == false ? overtimeTotal : 0m)
                - (TaxableDeductionsReducePcbBase ? taxableRegularDeductions : 0m)
        );

        decimal pcb;
        if (additionalTaxable > 0m)
        {
            // Monthly PCB on regular pay, plus the extra annual tax the additional pay causes.
            var epfRegular = _epf.Calculate(
                Math.Max(0m, epfWageRegular - taxableAdditionalAllowance),
                isMalaysianOrPr,
                Age60Above,
                setup,
                epfSetting
            );
            var regularPcb = _pcb.Calculate(pcbRegularBase, epfRegular.Employee, setup);
            var pcbWithAdditional = _pcb.Calculate(
                pcbRegularBase + additionalTaxable / 12m,
                epf.Employee,
                setup
            );
            pcb = regularPcb + Math.Max(0m, (pcbWithAdditional - regularPcb) * 12m);
        }
        else
        {
            pcb = _pcb.Calculate(pcbRegularBase, epf.Employee, setup);
        }
        pcb = RoundMoney(pcb);

        var allowanceRounded = RoundMoney(allowanceTotal);
        var nonTaxableAllowanceRounded = Math.Min(
            allowanceRounded,
            RoundMoney(nonTaxableAllowance)
        );
        var otherDeductionsRounded = RoundMoney(otherDeductions);
        var taxableDeductionsRounded = Math.Min(
            otherDeductionsRounded,
            RoundMoney(taxableDeductions)
        );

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
            Allowance = allowanceRounded,
            Overtime = RoundMoney(overtimeTotal),
            Bonus = bonusTotal,
            UnpaidLeaveDays = unpaidLeaveDays,
            UnpaidLeaveDeduction = RoundMoney(unpaidLeaveDeduction),
            GrossSalary = grossSalary,
            EpfEmployee = RoundMoney(epf.Employee),
            SocsoEmployee = RoundMoney(socso.Employee),
            EisEmployee = RoundMoney(eis.Employee),
            Pcb = pcb,
            OtherDeductions = otherDeductionsRounded,
            TotalDeductions = totalDeductions,
            NetSalary = RoundMoney(netSalary),
            EpfEmployer = RoundMoney(epf.Employer),
            SocsoEmployer = RoundMoney(socso.Employer),
            EisEmployer = RoundMoney(eis.Employer),
            TotalEmployerContribution = totalEmployer,
            TaxableAllowance = allowanceRounded - nonTaxableAllowanceRounded,
            NonTaxableAllowance = nonTaxableAllowanceRounded,
            TaxableDeductions = taxableDeductionsRounded,
            NonTaxableDeductions = otherDeductionsRounded - taxableDeductionsRounded,
            TaxablePay = RoundMoney(pcbRegularBase + additionalTaxable),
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

    private Task<List<EmployeeAllowance>> LoadActiveAllowancesAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken
    ) =>
        _context
            .EmployeeAllowance.Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .ToListAsync(cancellationToken);

    private Task<List<EmployeeDeduction>> LoadActiveDeductionsAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken
    ) =>
        _context
            .EmployeeDeduction.Where(x =>
                x.EmployeeID == employeeId
                && x.IsActive
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Read-only explanation of the allowance, other-deduction and unpaid-leave figures for a
    /// period. It runs the same calculations as <see cref="CalculateAsync"/> (same queries, same
    /// helpers), so the lines add up to the amounts payroll produces from the current records.
    /// </summary>
    public async Task<PayrollBreakdown> GetBreakdownAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken = default
    )
    {
        var salary = await GetEffectiveSalaryAsync(
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );
        var monthlySalary = salary?.BasicSalary ?? 0m;

        // Allowances
        var allowanceLines = new List<AllowanceBreakdownLine>();
        foreach (
            var allowance in await LoadActiveAllowancesAsync(
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            )
        )
        {
            var amount = await CalculateAllowanceAsync(
                allowance,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            if (amount == 0m)
                continue;

            decimal? quantity = IsDaily(allowance.Frequency)
                ? await _workingCalendar.CountWorkingDaysForEmployeeAsync(
                    employeeId,
                    periodStart,
                    periodEnd,
                    cancellationToken
                )
                : null;

            allowanceLines.Add(
                new AllowanceBreakdownLine(
                    allowance.AllowanceName,
                    allowance.Frequency,
                    allowance.Amount,
                    quantity,
                    RoundMoney(amount),
                    allowance.IsTaxable
                )
            );
        }

        // Other deductions
        var deductionLines = new List<DeductionBreakdownLine>();
        foreach (
            var deduction in await LoadActiveDeductionsAsync(
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            )
        )
        {
            var amount = await CalculateRecurringAmountAsync(
                deduction.Amount,
                deduction.Frequency,
                deduction.EffectiveFrom,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            if (amount == 0m)
                continue;

            decimal? quantity = IsDaily(deduction.Frequency)
                ? await _workingCalendar.CountWorkingDaysForEmployeeAsync(
                    employeeId,
                    periodStart,
                    periodEnd,
                    cancellationToken
                )
                : null;

            deductionLines.Add(
                new DeductionBreakdownLine(
                    deduction.DeductionName,
                    deduction.Frequency,
                    deduction.Amount,
                    quantity,
                    RoundMoney(amount),
                    Note: null,
                    IsTaxable: deduction.IsTaxable
                )
            );
        }

        var tabungHaji = await CalculateTabungHajiAsync(
            employeeId,
            monthlySalary,
            setup,
            periodStart,
            periodEnd,
            cancellationToken
        );
        if (tabungHaji.Amount > 0m)
        {
            deductionLines.Add(
                new DeductionBreakdownLine(
                    "Tabung Haji",
                    "Monthly",
                    tabungHaji.Amount,
                    null,
                    tabungHaji.Amount,
                    tabungHaji.Description
                )
            );
        }

        // Unpaid leave (same routine payroll uses, so the lines match the deduction)
        var unpaid = await CalculateUnpaidLeaveAsync(
            employeeId,
            monthlySalary,
            periodStart,
            periodEnd,
            setup,
            cancellationToken
        );

        return new PayrollBreakdown
        {
            MonthlySalary = RoundMoney(monthlySalary),
            Allowances = allowanceLines,
            Deductions = deductionLines,
            UnpaidLeave = unpaid.Lines ?? [],
            AllowanceTotal = RoundMoney(allowanceLines.Sum(x => x.Amount)),
            DeductionTotal = RoundMoney(deductionLines.Sum(x => x.Amount)),
            UnpaidLeaveDays = unpaid.Days,
            UnpaidLeaveTotal = unpaid.Amount,
        };
    }

    public sealed record TabungHajiResult(decimal Amount, string Description);

    /// <summary>
    /// Tabung Haji deduction for the period. Zero unless Tabung Haji is switched on in Payroll
    /// Setup and the employee has an enrolment covering the period. The enrolment can override the
    /// method, fixed amount and percentage; the company minimum and maximum then apply.
    /// </summary>
    public async Task<TabungHajiResult> CalculateTabungHajiAsync(
        long employeeId,
        decimal basicSalary,
        PayrollSetup setup,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken = default
    )
    {
        if (!setup.TabungHajiEnabled)
            return new TabungHajiResult(0m, "");

        var enrolment = await _context
            .EmployeeTabungHajiSettings.AsNoTracking()
            .Where(x =>
                x.EmployeeId == employeeId
                && x.Enabled
                && x.EffectiveFrom <= periodEnd
                && (x.EffectiveTo == null || x.EffectiveTo >= periodStart)
            )
            .OrderByDescending(x => x.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);

        if (enrolment == null)
            return new TabungHajiResult(0m, "");

        var method = TabungHajiMethods.IsValid(enrolment.Method)
            ? enrolment.Method!
            : setup.TabungHajiMethod;

        decimal amount;
        string description;

        if (method == TabungHajiMethods.PercentageOfBasic)
        {
            var percentage = enrolment.Percentage ?? setup.TabungHajiPercentage;
            amount = basicSalary * percentage / 100m;
            description = Loc.T("{0}% of basic salary RM {1}", percentage.ToString("0.####"), basicSalary.ToString("N2"));
        }
        else
        {
            amount = enrolment.FixedAmount ?? setup.TabungHajiFixedAmount;
            description = Loc.T("Fixed monthly amount");
        }

        amount = RoundMoney(Math.Max(0m, amount));
        if (amount <= 0m)
            return new TabungHajiResult(0m, "");

        var minimum = setup.TabungHajiMinimumAmount;
        var maximum = setup.TabungHajiMaximumAmount;

        if (minimum > 0m && amount < minimum)
        {
            amount = RoundMoney(minimum);
            description += Loc.T(", raised to the minimum RM {0}", minimum.ToString("N2"));
        }

        if (maximum > 0m && amount > maximum)
        {
            amount = RoundMoney(maximum);
            description += Loc.T(", limited to the maximum RM {0}", maximum.ToString("N2"));
        }

        return new TabungHajiResult(amount, description);
    }

    // false: a taxable deduction is only reported. true: it also lowers the PCB base.
    private static readonly bool TaxableDeductionsReducePcbBase = false;

    private static bool IsAdditionalRemuneration(string? frequency)
    {
        var f = (frequency ?? "").Trim();
        return f.Equals("yearly", StringComparison.OrdinalIgnoreCase)
            || f.Equals("onetime", StringComparison.OrdinalIgnoreCase)
            || f.Equals("one-time", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDaily(string? frequency) =>
        (frequency ?? "").Trim().Equals("daily", StringComparison.OrdinalIgnoreCase);

    private static string DescribeUnpaidBasis(string basis, int? fixedDays, PayrollSetup setup)
    {
        switch (basis)
        {
            case LeaveProrationBasis.CalendarDays:
                return Loc.T("Calendar days in the month");
            case LeaveProrationBasis.FixedDays:
                return Loc.T("Fixed {0} days", fixedDays is > 0 ? fixedDays.Value : 26);
            case LeaveProrationBasis.WorkingDays:
                return Loc.T("Working days in the month");
            default:
                return setup.UnpaidLeaveBasis switch
                {
                    "Fixed" =>
                        Loc.T("Fixed {0} days (company default)", setup.UnpaidLeaveFixedDays.GetValueOrDefault(26)),
                    "WorkingDays" => Loc.T("Working days in the month (company default)"),
                    _ => Loc.T("Calendar days in the month (company default)"),
                };
        }
    }

    private async Task<decimal> CalculateAllowanceAsync(
        EmployeeAllowance allowance,
        long employeeId,
        DateTime start,
        DateTime end,
        CancellationToken cancellationToken
    )
    {
        if (allowance.Frequency.Trim().Equals("yearly", StringComparison.OrdinalIgnoreCase))
            return allowance.EffectiveFrom.Month == start.Month ? allowance.Amount : 0m;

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
        if (frequency.Trim().Equals("yearly", StringComparison.OrdinalIgnoreCase))
            return effectiveFrom.Month == start.Month ? amount : 0m;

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

    /// <summary>
    /// Ordinary hourly rate (basic salary / divisor days / working hours per day), driven by the
    /// Ordinary Rate settings in Payroll Setup. Payroll and overtime claims both use this.
    /// </summary>
    public async Task<decimal> CalculateHourlyRateAsync(
        long employeeId,
        decimal basicSalary,
        PayrollSetup setup,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken = default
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

    private sealed record UnpaidLeaveResult(
        decimal Days,
        decimal Amount,
        List<UnpaidLeaveBreakdownLine>? Lines = null
    );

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
        var lines = new List<UnpaidLeaveBreakdownLine>();

        foreach (var application in applications.OrderBy(a => a.FromDate))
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

            lines.Add(
                new UnpaidLeaveBreakdownLine(
                    application.LeaveType,
                    application.FromDate.Date,
                    application.ToDate.Date,
                    application.Duration.Equals("Half day", StringComparison.OrdinalIgnoreCase),
                    Math.Round(days, 2, MidpointRounding.AwayFromZero),
                    DescribeUnpaidBasis(basis, leaveType.ProrationFixedDays, setup),
                    divisor,
                    RoundMoney(monthlySalary / divisor),
                    RoundMoney(monthlySalary / divisor * days)
                )
            );
        }

        return new UnpaidLeaveResult(
            Math.Round(totalDays, 2, MidpointRounding.AwayFromZero),
            RoundMoney(totalAmount),
            lines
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

    private Task<EffectiveSalary?> GetEffectiveSalaryAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken cancellationToken
    ) =>
        EmployeeSalaryLookup.GetEffectiveAsync(
            _context,
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );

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
