using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace HrmsLogin.Models;

// -----------------------------------------------------------------------------------------
// RETIRED COLUMNS. Payroll Setup no longer shows or writes these, and apart from the one
// fallback noted below nothing reads them. The columns remain only to avoid a database
// migration; they can be dropped in a later migration: IncompleteMonthBasis,
// IncompleteMonthFixedDays, NormalHoursPerDay (only a fallback in the hourly-rate calculation
// when WorkingHoursPerDay is 0; WorkingHoursPerDay is the one in use), OtEligibleWage, PublicHolidayWorkedDays,
// RestDayFullDayFactor, RestDayHalfDayFactor, WorkingDaysPerMonth (OrdinaryRate* is the one in
// use), Socso/Eis EmployeeMultiplier and EmployerMultiplier (the *Rate columns are the ones in
// use), EpfPercentageCalculationThreshold, BonusCalculationMethod, BonusDefaultAmount,
// BonusPercentage, BonusSalaryMonths, BonusProrateForIncompleteYear, BonusMinimumServiceMonths.
// -----------------------------------------------------------------------------------------
[Table("PayrollSetup")]
public class PayrollSetup
{
    [Key]
    public int Id { get; set; }

    // Retained for legacy data. Current company identifiers are bigint.
    public Guid? CompanyId { get; set; }
    public long? SettingsCompanyId { get; set; }

    // 1. Incomplete month divisor basis (Payroll.IncompleteMonthBasis)
    [Required]
    [MaxLength(50)]
    public string IncompleteMonthBasis { get; set; } = "CalendarDays";

    // 2. Incomplete month fixed days (Payroll.IncompleteMonthFixedDays)
    public int? IncompleteMonthFixedDays { get; set; } = 26;

    // 3. Normal hours of work per day (Payroll.NormalHoursPerDay)
    public int? NormalHoursPerDay { get; set; } = 8;

    // 4. Ordinary rate divisor basis (Payroll.OrdinaryRateBasis)
    [Required]
    [MaxLength(50)]
    public string OrdinaryRateBasis { get; set; } = "Fixed";

    // 5. Ordinary rate fixed days (Payroll.OrdinaryRateFixedDays)
    public int? OrdinaryRateFixedDays { get; set; } = 26;

    // 6. Overtime counts as wages for EPF (Payroll.OtEpfApplicable)
    public bool? OtEpfApplicable { get; set; } = true;

    // 7. Overtime entitlement wage ceiling (Payroll.OtEligibleWage)
    [Column(TypeName = "decimal(18,2)")]
    public decimal? OtEligibleWage { get; set; } = 4000.00m;

    // 8. Overtime is taxable for PCB (Payroll.OtPcbApplicable)
    public bool? OtPcbApplicable { get; set; } = true;

    // 9. Overtime multiplier - normal working day (Payroll.OtRateNormalDay)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? OtRateNormalDay { get; set; } = 1.50m;

    // 10. Overtime multiplier - public holiday (Payroll.OtRatePublicHoliday)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? OtRatePublicHoliday { get; set; } = 3.00m;

    // 11. Overtime multiplier - rest day (Payroll.OtRateRestDay)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? OtRateRestDay { get; set; } = 2.00m;

    // 12. Public holiday - days of pay for working it (Payroll.PublicHolidayWorkedDays)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? PublicHolidayWorkedDays { get; set; } = 2.00m;

    // 13. Rest day - days of pay beyond half, up to normal hours (Payroll.RestDayFullDayFactor)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? RestDayFullDayFactor { get; set; } = 1.00m;

    // 14. Rest day - days of pay for half normal hours or less (Payroll.RestDayHalfDayFactor)
    [Column(TypeName = "decimal(5,2)")]
    public decimal? RestDayHalfDayFactor { get; set; } = 0.50m;

    // 15. Unpaid leave divisor basis (Payroll.UnpaidLeaveBasis)
    [Required]
    [MaxLength(50)]
    public string UnpaidLeaveBasis { get; set; } = "StatutoryIncompleteMonth";

    // 16. Unpaid leave fixed days (Payroll.UnpaidLeaveFixedDays)
    public int? UnpaidLeaveFixedDays { get; set; } = 26;

    // Audit Fields
    public DateTime LastUpdatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(450)]
    public string? LastUpdatedBy { get; set; }

    // Daily wage
    [Column(TypeName = "decimal(18,2)")]
    public decimal WorkingDaysPerMonth { get; set; } = 26m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal WorkingHoursPerDay { get; set; } = 8m;

    // SOCSO / PERKESO
    [Column(TypeName = "decimal(18,6)")]
    public decimal SocsoEmployeeMultiplier { get; set; } = 0.005m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal SocsoEmployerMultiplier { get; set; } = 0.0175m;

    // EIS
    [Column(TypeName = "decimal(18,6)")]
    public decimal EisEmployeeMultiplier { get; set; } = 0.002m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal EisEmployerMultiplier { get; set; } = 0.002m;

    // PCB
    [Column(TypeName = "decimal(18,6)")]
    public decimal PcbMultiplier { get; set; } = 1.00m;

    // =========================================================
    // STATUTORY RATE / RULE SETTINGS
    // =========================================================

    // EPF / KWSP
    [Column(TypeName = "decimal(18,6)")]
    public decimal EpfEmployeeRate { get; set; } = 0.11m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal EpfEmployerRateBelowThreshold { get; set; } = 0.13m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal EpfEmployerRateAboveThreshold { get; set; } = 0.12m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal EpfEmployerRateThreshold { get; set; } = 5000m;

    // EPF rates for employees aged 60 and above (employee EPF setting "Under 60" unticked)
    [Column(TypeName = "decimal(18,6)")]
    public decimal EpfEmployeeRateAge60Plus { get; set; } = 0m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal EpfEmployerRateAge60Plus { get; set; } = 0.04m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal EpfPercentageCalculationThreshold { get; set; } = 20000m;
    public string EpfCalculationMode { get; set; } = "Formula";
    public string SocsoCalculationMode { get; set; } = "Formula"; // Formula | Schedule
    public string EisCalculationMode { get; set; } = "Formula";

    // SOCSO / PERKESO
    [Column(TypeName = "decimal(18,6)")]
    public decimal SocsoEmployeeRate { get; set; } = 0.005m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal SocsoEmployerRate { get; set; } = 0.0175m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal SocsoWageCeiling { get; set; } = 6000m;

    // EIS
    [Column(TypeName = "decimal(18,6)")]
    public decimal EisEmployeeRate { get; set; } = 0.002m;

    [Column(TypeName = "decimal(18,6)")]
    public decimal EisEmployerRate { get; set; } = 0.002m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal EisWageCeiling { get; set; } = 6000m;

    // PCB / MTD
    [Column(TypeName = "decimal(18,2)")]
    public decimal PcbIndividualRelief { get; set; } = 9000m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PcbEpfReliefLimit { get; set; } = 4000m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PcbMinimumAmount { get; set; } = 10m;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PcbRoundingUnit { get; set; } = 0.05m;

    [MaxLength(20)]
    public string PcbSpecificationVersion { get; set; } = "2026";

    public ICollection<PcbTaxBracket> PcbTaxBrackets { get; set; } = new List<PcbTaxBracket>();

    // =========================================================
    // YEAR-END BONUS SETTINGS
    // =========================================================

    public bool BonusEnabled { get; set; } = true;

    [Required, MaxLength(30)]
    public string BonusCalculationMethod { get; set; } = "MonthsOfSalary";

    // Supported: FixedAmount, PercentageOfSalary, MonthsOfSalary

    [Column(TypeName = "decimal(18,2)")]
    public decimal BonusDefaultAmount { get; set; } = 0m;

    [Column(TypeName = "decimal(9,4)")]
    public decimal BonusPercentage { get; set; } = 0m;

    [Column(TypeName = "decimal(9,4)")]
    public decimal BonusSalaryMonths { get; set; } = 1m;

    public bool BonusProrateForIncompleteYear { get; set; } = true;

    public int BonusMinimumServiceMonths { get; set; } = 3;

    public bool BonusRequireApproval { get; set; } = true;

    // -----------------------------------------------------------------------------------------
    // Tabung Haji: an employee-authorised salary deduction paid into the employee's Tabung Haji
    // account. Employee only (no employer part). Only employees enrolled on the Employee Tabung
    // Haji page are deducted. These are the company defaults; an enrolment can override them.
    // -----------------------------------------------------------------------------------------
    public bool TabungHajiEnabled { get; set; }

    /// <summary>FixedAmount or PercentageOfBasic (see TabungHajiMethods).</summary>
    [Required]
    [MaxLength(30)]
    public string TabungHajiMethod { get; set; } = TabungHajiMethods.FixedAmount;

    [Column(TypeName = "decimal(18,2)")]
    public decimal TabungHajiFixedAmount { get; set; }

    /// <summary>Percent of basic salary: 5 means 5%.</summary>
    [Column(TypeName = "decimal(9,4)")]
    public decimal TabungHajiPercentage { get; set; }

    /// <summary>Smallest monthly deduction when an employee is deducted at all. 0 = no minimum.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TabungHajiMinimumAmount { get; set; }

    /// <summary>Largest monthly deduction. 0 = no maximum.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal TabungHajiMaximumAmount { get; set; }
}
