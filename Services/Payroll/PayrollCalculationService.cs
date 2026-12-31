using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Pages.Payroll.StatutoryPayments;
using HrmsLogin.Services.Localization;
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
    public int? EpfScheduleId { get; init; }
    public string EpfMethod { get; init; } = "Formula";
    public decimal SocsoEmployer { get; init; }
    public decimal EisEmployer { get; init; }
    public decimal TotalEmployerContribution { get; init; }
    public decimal TaxableAllowance { get; init; }
    public decimal NonTaxableAllowance { get; init; }
    public decimal TaxableDeductions { get; init; }
    public decimal NonTaxableDeductions { get; init; }
    public decimal TaxablePay { get; init; }
    public EmployeePcbHistory? PcbHistory { get; init; }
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
    private readonly EpfScheduleService _epfSchedules;

    // Payroll runs calculate employees sequentially in one request. Each employee
    // should use the same verified statutory tables for the run's tax year.
    private readonly Dictionary<
        int,
        (List<PcbTaxBracket> Brackets, List<PcbTaxRelief> Reliefs)
    > _pcbTables = new();
    private readonly ContributionScheduleService _contributionSchedules;

    public PayrollCalculationService(
        HrmsDbContext context,
        WorkingCalendarService workingCalendar,
        EpfScheduleService epfSchedules,
        ContributionScheduleService contributionSchedules
    )
    {
        _context = context;
        _workingCalendar = workingCalendar;
        _epfSchedules = epfSchedules;
        _contributionSchedules = contributionSchedules;
    }

    internal sealed record RunInputs(
        ILookup<long, EmployeeAllowance> Allowances,
        ILookup<long, EmployeeDeduction> Deductions,
        IReadOnlyDictionary<long, decimal> Overtime,
        IReadOnlyDictionary<long, decimal> Bonuses
    );

    internal async Task<RunInputs> LoadRunInputsAsync(
        long[] employeeIds,
        DateTime periodStart,
        DateTime periodEnd,
        int? payrollRunId,
        CancellationToken ct
    )
    {
        if (employeeIds.Length == 0)
            return new(
                Array.Empty<EmployeeAllowance>().ToLookup(row => row.EmployeeID),
                Array.Empty<EmployeeDeduction>().ToLookup(row => row.EmployeeID),
                new Dictionary<long, decimal>(),
                new Dictionary<long, decimal>()
            );

        var allowances = await ActiveAllowances(periodStart, periodEnd)
            .AsNoTracking()
            .Where(row => employeeIds.Contains(row.EmployeeID))
            .ToListAsync(ct);
        var deductions = await ActiveDeductions(periodStart, periodEnd)
            .AsNoTracking()
            .Where(row => employeeIds.Contains(row.EmployeeID))
            .ToListAsync(ct);
        var overtime = await ApprovedOvertime(periodEnd, payrollRunId)
            .Where(row => employeeIds.Contains(row.EmployeeID))
            .GroupBy(row => row.EmployeeID)
            .Select(group => new { EmployeeId = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.EmployeeId, row => row.Amount, ct);
        var bonuses = await ApprovedBonuses(periodStart, payrollRunId)
            .Where(row => employeeIds.Contains(row.EmployeeId))
            .GroupBy(row => row.EmployeeId)
            .Select(group => new { EmployeeId = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToDictionaryAsync(row => row.EmployeeId, row => row.Amount, ct);
        return new(
            allowances.ToLookup(row => row.EmployeeID),
            deductions.ToLookup(row => row.EmployeeID),
            overtime,
            bonuses
        );
    }

    /// <param name="payrollRunId">
    /// The run being (re)calculated, when it already exists. Approved overtime and bonuses are
    /// locked to a run when it is created, so a refresh of that run must still see its own items.
    /// </param>
    public Task<PayrollCalculationResult> CalculateAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken = default,
        int? payrollRunId = null
    ) =>
        CalculateAsync(
            employeeId,
            periodStart,
            periodEnd,
            setup,
            cancellationToken,
            payrollRunId,
            null
        );

    internal async Task<PayrollCalculationResult> CalculateAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        PayrollSetup setup,
        CancellationToken cancellationToken,
        int? payrollRunId,
        RunInputs? inputs
    )
    {
        var salary = await GetEffectiveSalaryAsync(
            employeeId,
            periodStart,
            periodEnd,
            cancellationToken
        );
        if (salary == null)
            throw new InvalidOperationException(
                Loc.T(
                    "Employee {0} does not have a valid salary record effective for {1}.",
                    employeeId,
                    periodStart.ToString("yyyy-MM")
                )
            );

        // ---------------- allowances: taxable / non-taxable, regular / additional ----------------
        var allowances =
            inputs?.Allowances[employeeId]
            ?? await LoadActiveAllowancesAsync(
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );

        decimal allowanceTotal = 0m,
            regularTaxable = 0m,
            regularNonTaxable = 0m,
            additionalTaxable = 0m,
            additionalNonTaxable = 0m;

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

            // Yearly and one-time payments are additional remuneration for MTD.
            var additional = IsAdditionalRemuneration(allowance.Frequency);
            if (allowance.IsTaxable)
            {
                if (additional)
                    additionalTaxable += amount;
                else
                    regularTaxable += amount;
            }
            else
            {
                if (additional)
                    additionalNonTaxable += amount;
                else
                    regularNonTaxable += amount;
            }
        }
        var additionalAllowance = additionalTaxable + additionalNonTaxable;
        var nonTaxableAllowance = regularNonTaxable + additionalNonTaxable;

        // ---------------- other deductions ----------------
        var deductions =
            inputs?.Deductions[employeeId]
            ?? await LoadActiveDeductionsAsync(
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
        decimal otherDeductions = 0m,
            taxableDeductions = 0m;
        foreach (var deduction in deductions)
        {
            var amount = await CalculateRecurringAmountAsync(
                deduction.Amount,
                deduction.Frequency,
                deduction.EffectiveFrom,
                deduction.EffectiveTo,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            otherDeductions += amount;
            if (deduction.IsTaxable)
                taxableDeductions += amount; // reported only; no effect on MTD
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

        // ---------------- approved overtime (unchanged) ----------------
        var overtimeTotal =
            inputs?.Overtime.GetValueOrDefault(employeeId)
            ?? await ApprovedOvertime(periodEnd, payrollRunId)
                .Where(row => row.EmployeeID == employeeId)
                .SumAsync(row => row.Amount, cancellationToken);
        var bonusTotal = RoundMoney(
            inputs?.Bonuses.GetValueOrDefault(employeeId)
                ?? await ApprovedBonuses(periodStart, payrollRunId)
                    .Where(row => row.EmployeeId == employeeId)
                    .SumAsync(row => row.Amount, cancellationToken)
        );

        var unpaidLeave = await CalculateUnpaidLeaveAsync(
            employeeId,
            salary.BasicSalary,
            periodStart,
            periodEnd,
            setup,
            cancellationToken
        );
        var unpaidLeaveDeduction = unpaidLeave.Amount;

        // ---------------- gross and payable pay ----------------
        var regularEarnings = salary.BasicSalary + allowanceTotal + overtimeTotal;
        var grossSalary = RoundMoney(regularEarnings + bonusTotal);

        var payableRegular = Math.Max(0m, regularEarnings - unpaidLeaveDeduction);
        var payableGross = payableRegular + bonusTotal;
        var payableNormal = Math.Max(0m, payableRegular - additionalAllowance);

        // ---------------- EPF / SOCSO / EIS ----------------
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
        var age60Above = epfSetting?.Age60Above ?? false;

        var epfSchedule =
            setup.EpfCalculationMode == EpfCalculationModes.Schedule && epfSetting?.IsExempt != true
                ? await _epfSchedules.LoadAsync(periodEnd, cancellationToken)
                : null;
        var epfPart = EpfScheduleService.ResolvePart(isMalaysianOrPr, age60Above);

        // Throw rather than silently switching method, as you do for unverified PCB years.
        if (epfSchedule != null && !epfSchedule.HasPart(epfPart))
            throw new InvalidOperationException(
                Loc.T(
                    "EPF is set to Schedule, but there is no verified Part {0} schedule effective for {1} (employee {2}).",
                    epfPart,
                    periodEnd.ToString("yyyy-MM"),
                    employeeId
                )
            );

        var epfUsedFormula = false;

        EpfAmounts CalcEpf(decimal wage)
        {
            if (epfSchedule != null)
            {
                if (wage <= 0m)
                    return new EpfAmounts(0m, 0m);
                if (epfSchedule.TryGetAmounts(epfPart, wage, out var fromTable))
                {
                    if (
                        epfSetting?.EmployeeRateOverride == null
                        && epfSetting?.EmployerRateOverride == null
                    )
                        return fromTable;
                    var formula = _epf.Calculate(
                        wage,
                        isMalaysianOrPr,
                        age60Above,
                        setup,
                        epfSetting
                    );
                    epfUsedFormula = true;
                    return new EpfAmounts(
                        epfSetting.EmployeeRateOverride.HasValue
                            ? formula.Employee
                            : fromTable.Employee,
                        epfSetting.EmployerRateOverride.HasValue
                            ? formula.Employer
                            : fromTable.Employer
                    );
                }
                epfUsedFormula = true; // above the top band: formula applies
            }

            var r = _epf.Calculate(wage, isMalaysianOrPr, age60Above, setup, epfSetting);
            return new EpfAmounts(r.Employee, r.Employer);
        }

        var epfWageRegular = Math.Max(
            0m,
            payableRegular - (setup.OtEpfApplicable == false ? overtimeTotal : 0m)
        );
        var epfWageNormal = Math.Max(0m, epfWageRegular - additionalAllowance);

        var epf = CalcEpf(epfWageRegular + bonusTotal);
        var epfNormal = CalcEpf(epfWageNormal);
        var useSocsoTable = setup.SocsoCalculationMode == EpfCalculationModes.Schedule;
        var useEisTable = setup.EisCalculationMode == EpfCalculationModes.Schedule;
        var contribTables =
            useSocsoTable || useEisTable
                ? await _contributionSchedules.LoadAsync(periodEnd, cancellationToken)
                : null;

        (decimal Employee, decimal Employer) FromTable(string scheme, bool secondCategory)
        {
            if (
                !contribTables!.TryGetAmounts(
                    scheme,
                    payableGross,
                    secondCategory,
                    out var a,
                    out _
                )
            )
                throw new InvalidOperationException(
                    Loc.T(
                        "{0} is set to Schedule, but there is no verified {0} schedule effective for {1}.",
                        scheme,
                        periodEnd.ToString("yyyy-MM")
                    )
                );
            return (a.Employee, a.Employer);
        }

        var socso = useSocsoTable
            ? FromTable(
                ContributionSchemes.Socso,
                ContributionScheduleService.UsesSecondCategory(age60Above)
            )
            : (
                (Func<(decimal Employee, decimal Employer)>)(
                    () =>
                    {
                        var r = _socso.Calculate(payableGross, setup);
                        return (r.Employee, r.Employer);
                    }
                )
            )();

        var eis = useEisTable
            ? FromTable(ContributionSchemes.Eis, false)
            : (
                (Func<(decimal Employee, decimal Employer)>)(
                    () =>
                    {
                        var r = _eis.Calculate(payableGross, setup);
                        return (r.Employee, r.Employer);
                    }
                )
            )();

        // ---------------- PCB (LHDN computerized calculation) ----------------
        // Y1: taxable normal pay. Non-taxable allowances and, when configured, overtime are left out.
        var taxableNormal = Math.Max(
            0m,
            payableNormal
                - regularNonTaxable
                - (setup.OtPcbApplicable == false ? overtimeTotal : 0m)
        );
        // Yt: bonus and taxable yearly / one-time allowances.
        var taxableAdditional = bonusTotal + additionalTaxable;

        var pcbHistory = await CalculatePcbAsync(
            employeeId,
            setup,
            periodStart,
            taxableNormal,
            epfNormal.Employee,
            taxableAdditional,
            Math.Max(0m, epf.Employee - epfNormal.Employee),
            cancellationToken
        );
        var pcb = RoundMoney(pcbHistory.MtdPaid);

        // ---------------- totals ----------------
        var allowanceRounded = RoundMoney(allowanceTotal);
        var nonTaxableRounded = Math.Min(allowanceRounded, RoundMoney(nonTaxableAllowance));
        var otherRounded = RoundMoney(otherDeductions);
        var taxableDedRounded = Math.Min(otherRounded, RoundMoney(taxableDeductions));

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
            UnpaidLeaveDays = unpaidLeave.Days,
            UnpaidLeaveDeduction = RoundMoney(unpaidLeaveDeduction),
            GrossSalary = grossSalary,
            EpfEmployee = RoundMoney(epf.Employee),
            SocsoEmployee = RoundMoney(socso.Employee),
            EisEmployee = RoundMoney(eis.Employee),
            Pcb = pcb,
            OtherDeductions = otherRounded,
            TotalDeductions = totalDeductions,
            NetSalary = netSalary,
            EpfEmployer = RoundMoney(epf.Employer),
            EpfScheduleId = epfSchedule?.ScheduleIdFor(epfPart),
            EpfMethod =
                epfSchedule == null ? "Formula"
                : epfUsedFormula ? "Schedule+Formula"
                : "Schedule",
            SocsoEmployer = RoundMoney(socso.Employer),
            EisEmployer = RoundMoney(eis.Employer),
            TotalEmployerContribution = totalEmployer,

            TaxableAllowance = allowanceRounded - nonTaxableRounded,
            NonTaxableAllowance = nonTaxableRounded,
            TaxableDeductions = taxableDedRounded,
            NonTaxableDeductions = otherRounded - taxableDedRounded,
            TaxablePay = RoundMoney(taxableNormal + taxableAdditional),
            PcbHistory = pcbHistory,
        };
    }

    private static bool IsAdditionalRemuneration(string? frequency)
    {
        var f = (frequency ?? "").Trim();
        return f.Equals("yearly", StringComparison.OrdinalIgnoreCase)
            || f.Equals("onetime", StringComparison.OrdinalIgnoreCase)
            || f.Equals("one-time", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Builds the MTD inputs from the profile, claims and earlier months, then runs the LHDN calculation.</summary>
    private async Task<EmployeePcbHistory> CalculatePcbAsync(
        long employeeId,
        PayrollSetup setup,
        DateTime periodStart,
        decimal y1,
        decimal k1,
        decimal yt,
        decimal kt,
        CancellationToken ct
    )
    {
        var year = periodStart.Year;
        var month = periodStart.Month;

        var (brackets, reliefs) = await LoadPcbTablesAsync(year, ct);
        var profile = await _context
            .Set<EmployeePcbProfile>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.EmployeeId == employeeId && p.TaxYear == year, ct);

        decimal Limit(string code, decimal fallback) =>
            reliefs.FirstOrDefault(r => r.Code == code)?.AnnualLimit ?? fallback;
        var reliefById = reliefs.ToDictionary(r => r.Id);

        // Earlier months of this year
        var earlier = await _context
            .Set<EmployeePcbHistory>()
            .AsNoTracking()
            .Where(h =>
                h.EmployeeId == employeeId
                && h.TaxYear == year
                && h.TaxMonth < month
                && (
                    h.PayrollRunId == null
                    || _context.PayrollItems.Any(item =>
                        item.PayrollRunId == h.PayrollRunId
                        && item.EmployeeId == employeeId
                        && !item.IsExcluded
                    )
                )
            )
            .ToListAsync(ct);

        // Approved TP1 claims: each relief and group is capped across the year, month by month.
        var claims = await _context
            .Set<EmployeePcbReliefClaim>()
            .AsNoTracking()
            .Where(c =>
                c.EmployeeId == employeeId
                && c.TaxYear == year
                && c.TaxMonth <= month
                && c.Status == "Approved"
            )
            .OrderBy(c => c.TaxMonth)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);

        decimal lpPrior = 0m,
            lpCurrent = 0m,
            zakatPrior = 0m,
            zakatCurrent = 0m;
        var itemUsed = new Dictionary<int, decimal>();
        var groupUsed = new Dictionary<string, decimal>();
        foreach (var c in claims)
        {
            if (c.ClaimType == "Zakat")
            {
                if (c.TaxMonth < month)
                    zakatPrior += c.Amount;
                else
                    zakatCurrent += c.Amount;
                continue;
            }

            if (c.ReliefId is not int id || !reliefById.TryGetValue(id, out var relief))
                continue;

            var room = Math.Max(0m, relief.AnnualLimit - itemUsed.GetValueOrDefault(id));
            if (!string.IsNullOrEmpty(relief.GroupCode) && relief.GroupLimit is decimal groupLimit)
                room = Math.Min(
                    room,
                    Math.Max(0m, groupLimit - groupUsed.GetValueOrDefault(relief.GroupCode))
                );

            var allowed = Math.Min(c.Amount, room);
            itemUsed[id] = itemUsed.GetValueOrDefault(id) + allowed;
            if (!string.IsNullOrEmpty(relief.GroupCode))
                groupUsed[relief.GroupCode] =
                    groupUsed.GetValueOrDefault(relief.GroupCode) + allowed;

            if (c.TaxMonth < month)
                lpPrior += allowed;
            else
                lpCurrent += allowed;
        }

        var input = new PcbInput
        {
            Month = month,
            IsResident = profile?.ResidencyStatus != "NonResident",
            Category = profile?.TaxCategory ?? 1,
            QualifyingChildren = profile?.QualifyingChildCount ?? 0,
            IsDisabled = profile?.IsDisabledIndividual ?? false,
            IsSpouseDisabled = profile?.IsSpouseDisabled ?? false,

            GrossNormal = y1,
            EpfNormal = k1,
            GrossAdditional = yt,
            EpfAdditional = kt,

            AccGross =
                earlier.Sum(h => h.GrossNormal + h.GrossAdditional)
                + (profile?.BroughtForwardGross ?? 0m),
            AccEpf =
                earlier.Sum(h => h.EpfNormal + h.EpfAdditional)
                + (profile?.BroughtForwardEpf ?? 0m),
            AccMtd = earlier.Sum(h => h.MtdPaid) + (profile?.BroughtForwardMtd ?? 0m),
            AccReliefs = lpPrior + (profile?.BroughtForwardReliefs ?? 0m),
            AccZakat = zakatPrior + (profile?.BroughtForwardZakat ?? 0m),
            ReliefsCurrent = lpCurrent,
            ZakatCurrent = zakatCurrent,

            IndividualRelief = setup.PcbIndividualRelief,
            SpouseRelief = Limit("SPOUSE", 4000m),
            DisabledIndividualRelief = Limit("DISABLED_INDIVIDUAL", 7000m),
            DisabledSpouseRelief = Limit("DISABLED_SPOUSE", 6000m),
            ChildRelief = Limit("CHILD", 2000m),
            EpfLimit = setup.PcbEpfReliefLimit,
            MinimumAmount = setup.PcbMinimumAmount,
            RoundingUnit = setup.PcbRoundingUnit,

            Brackets = brackets
                .Select(b => new PcbBracketRow(
                    b.LowerLimit,
                    b.UpperLimit,
                    b.TaxRate,
                    b.BaseTaxCategory1And3,
                    b.BaseTaxCategory2
                ))
                .ToList(),
        };

        var r = _pcb.Calculate(input);

        return new EmployeePcbHistory
        {
            EmployeeId = employeeId,
            TaxYear = year,
            TaxMonth = month,
            ResidencyStatus = input.IsResident ? "Resident" : "NonResident",
            TaxCategory = input.Category,
            UsedDefaultProfile = profile == null,
            GrossNormal = y1,
            EpfNormal = k1,
            GrossAdditional = yt,
            EpfAdditional = kt,
            ReliefsCurrentMonth = lpCurrent,
            ZakatCurrentMonth = zakatCurrent,
            AccGross = input.AccGross,
            AccEpf = input.AccEpf,
            AccReliefs = input.AccReliefs,
            AccMtd = input.AccMtd,
            AccZakat = input.AccZakat,
            RemainingMonths = r.RemainingMonths,
            CompulsoryReliefs = r.CompulsoryReliefs,
            ChargeableIncome = r.ChargeableIncome,
            BandLower = r.BandLower,
            Rate = r.Rate,
            BaseTax = r.BaseTax,
            AnnualTax = Math.Round(r.AnnualTax, 2),
            NormalMtd = r.NormalMtd,
            NetNormalMtd = r.NetNormalMtd,
            AdditionalMtd = r.AdditionalMtd,
            MtdPaid = r.TotalMtd,
            SpecVersion = setup.PcbSpecificationVersion,
            Notes =
                profile == null
                    ? "No PCB profile: treated as resident, category 1, no children."
                    : null,
        };
    }

    private async Task<(
        List<PcbTaxBracket> Brackets,
        List<PcbTaxRelief> Reliefs
    )> LoadPcbTablesAsync(int year, CancellationToken ct)
    {
        if (_pcbTables.TryGetValue(year, out var cached))
            return cached;

        // The year must have been verified on Payroll > PCB Tax Tables before PCB is calculated.
        var taxYear = await _context
            .Set<PcbTaxYear>()
            .AsNoTracking()
            .FirstOrDefaultAsync(y => y.TaxYear == year, ct);
        if (taxYear is not { IsVerified: true })
            throw new InvalidOperationException(
                $"The {year} PCB tax tables have not been verified. Open Payroll > PCB Tax Tables, "
                    + "check them against LHDN's schedule and verify the year."
            );

        // One set of bands per year (the LHDN table is the same for every company).
        var ownerId = await _context
            .Set<PcbTaxBracket>()
            .AsNoTracking()
            .Where(b => b.IsActive && b.TaxYear == year)
            .OrderBy(b => b.PayrollSetupId)
            .Select(b => (int?)b.PayrollSetupId)
            .FirstOrDefaultAsync(ct);

        var brackets =
            ownerId == null
                ? new List<PcbTaxBracket>()
                : await _context
                    .Set<PcbTaxBracket>()
                    .AsNoTracking()
                    .Where(b => b.IsActive && b.TaxYear == year && b.PayrollSetupId == ownerId)
                    .OrderBy(b => b.LowerLimit)
                    .ToListAsync(ct);

        if (brackets.Count == 0)
            throw new InvalidOperationException($"No PCB tax brackets are set up for {year}.");
        var reliefs = await _context
            .Set<PcbTaxRelief>()
            .AsNoTracking()
            .Where(r => r.IsActive && r.TaxYear == year)
            .ToListAsync(ct);
        return _pcbTables[year] = (brackets, reliefs);
    }

    public Task SavePcbHistoryAsync(
        int payrollRunId,
        EmployeePcbHistory? snapshot,
        CancellationToken ct = default
    ) =>
        snapshot is null ? Task.CompletedTask : SavePcbHistoriesAsync(payrollRunId, [snapshot], ct);

    internal async Task SavePcbHistoriesAsync(
        int payrollRunId,
        IReadOnlyList<EmployeePcbHistory> snapshots,
        CancellationToken ct
    )
    {
        var histories = _context.Set<EmployeePcbHistory>();
        foreach (var period in snapshots.GroupBy(row => (row.TaxYear, row.TaxMonth)))
        {
            var employeeIds = period.Select(row => row.EmployeeId).Distinct().ToArray();
            var existing = (
                await histories
                    .Where(row =>
                        row.TaxYear == period.Key.TaxYear
                        && row.TaxMonth == period.Key.TaxMonth
                        && employeeIds.Contains(row.EmployeeId)
                    )
                    .ToListAsync(ct)
            ).ToDictionary(row => row.EmployeeId);
            foreach (var snapshot in period)
            {
                snapshot.PayrollRunId = payrollRunId;
                if (!existing.TryGetValue(snapshot.EmployeeId, out var saved))
                {
                    histories.Add(snapshot);
                    existing.Add(snapshot.EmployeeId, snapshot);
                    continue;
                }

                snapshot.Id = saved.Id;
                snapshot.CreatedAt = saved.CreatedAt;
                _context.Entry(saved).CurrentValues.SetValues(snapshot);
            }
        }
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
                && x.PayrollRunID == null
                && x.ApprovedAt != null
                && x.RejectedAt == null
                && string.Compare(x.PayPeriod, payPeriodKey) <= 0
            )
            .ToListAsync(cancellationToken);
        foreach (var bonus in bonuses)
            bonus.PayrollRunID = payrollRunId;
    }

    private IQueryable<EmployeeOvertimePay> ApprovedOvertime(
        DateTime periodEnd,
        int? payrollRunId
    ) =>
        _context.EmployeeOvertimePay.Where(row =>
            row.Status == "Approved"
            && (row.PayrollRunID == null || row.PayrollRunID == payrollRunId)
            && row.OvertimeDate <= periodEnd
        );

    private IQueryable<EmployeeBonus> ApprovedBonuses(DateTime periodStart, int? payrollRunId)
    {
        var period = periodStart.ToString("yyyy-MM");
        return _context.EmployeeBonuses.Where(row =>
            row.ApprovedAt != null
            && row.RejectedAt == null
            && (row.PayrollRunID == null || row.PayrollRunID == payrollRunId)
            && string.Compare(row.PayPeriod, period) <= 0
        );
    }

    private IQueryable<EmployeeAllowance> ActiveAllowances(
        DateTime periodStart,
        DateTime periodEnd
    ) =>
        _context.EmployeeAllowance.Where(row =>
            row.IsActive
            && row.EffectiveFrom <= periodEnd
            && (row.EffectiveTo == null || row.EffectiveTo >= periodStart)
        );

    private Task<List<EmployeeAllowance>> LoadActiveAllowancesAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken ct
    ) =>
        ActiveAllowances(periodStart, periodEnd)
            .Where(row => row.EmployeeID == employeeId)
            .ToListAsync(ct);

    private IQueryable<EmployeeDeduction> ActiveDeductions(
        DateTime periodStart,
        DateTime periodEnd
    ) =>
        _context.EmployeeDeduction.Where(row =>
            row.IsActive
            && row.EffectiveFrom <= periodEnd
            && (row.EffectiveTo == null || row.EffectiveTo >= periodStart)
        );

    private Task<List<EmployeeDeduction>> LoadActiveDeductionsAsync(
        long employeeId,
        DateTime periodStart,
        DateTime periodEnd,
        CancellationToken ct
    ) =>
        ActiveDeductions(periodStart, periodEnd)
            .Where(row => row.EmployeeID == employeeId)
            .ToListAsync(ct);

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

            decimal? quantity = IsDaily(allowance.Frequency) ? amount / allowance.Amount : null;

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
                deduction.EffectiveTo,
                employeeId,
                periodStart,
                periodEnd,
                cancellationToken
            );
            if (amount == 0m)
                continue;

            decimal? quantity = IsDaily(deduction.Frequency) ? amount / deduction.Amount : null;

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
            description = Loc.T(
                "{0}% of basic salary RM {1}",
                percentage.ToString("0.####"),
                basicSalary.ToString("N2")
            );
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
                    "Fixed" => Loc.T(
                        "Fixed {0} days (company default)",
                        setup.UnpaidLeaveFixedDays.GetValueOrDefault(26)
                    ),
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
                allowance.EffectiveFrom.Date > start.Date ? allowance.EffectiveFrom : start,
                allowance.EffectiveTo is { } allowanceEnd && allowanceEnd.Date < end.Date
                    ? allowanceEnd
                    : end,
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
        DateTime? effectiveTo,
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
                effectiveFrom.Date > start.Date ? effectiveFrom : start,
                effectiveTo is { } deductionEnd && deductionEnd.Date < end.Date
                    ? deductionEnd
                    : end,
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

    public const decimal DefaultOtNormal = 1.50m;
    public const decimal DefaultOtRestDay = 2.00m;
    public const decimal DefaultOtPublicHoliday = 3.00m;

    public static bool TryGetOtMultiplier(
        string? overtimeType,
        PayrollSetup setup,
        out decimal multiplier
    )
    {
        switch (overtimeType)
        {
            case "Normal":
                multiplier = setup.OtRateNormalDay ?? DefaultOtNormal;
                return true;
            case "Rest Day":
                multiplier = setup.OtRateRestDay ?? DefaultOtRestDay;
                return true;
            case "Public Holiday":
                multiplier = setup.OtRatePublicHoliday ?? DefaultOtPublicHoliday;
                return true;
            default:
                multiplier = 0m;
                return false;
        }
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

        var userIds = _context
            .Users.Where(row => row.EmployeeId == employeeId)
            .Select(row => row.Id.ToString());

        var applications = await _context
            .LeaveApplications.Where(x =>
                userIds.Contains(x.UserId)
                && (x.CompanyId == null || x.CompanyId == employee.CompanyId)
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

    private static decimal RoundMoney(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
