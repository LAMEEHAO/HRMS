using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

public class PayrollSetupModel : PageModel
{
    private readonly HrmsDbContext _context;

    private readonly IHrmsAuditWriter _audit;
    private readonly WorkingCalendarService _workingCalendar;
    private readonly ICurrentCompanyContext _companyContext;

    public PayrollSetupModel(
        HrmsDbContext context,
        IHrmsAuditWriter audit,
        WorkingCalendarService workingCalendar,
        ICurrentCompanyContext companyContext
    )
    {
        _context = context;
        _audit = audit;
        _workingCalendar = workingCalendar;
        _companyContext = companyContext;
    }

    // =========================================================
    // INPUT MODEL
    // =========================================================

    [BindProperty]
    public InputModel Input { get; set; } = new();
    public List<PcbBracketInput> PcbTaxBrackets { get; set; } = new();

    // =========================================================
    // ACTIVE TAB
    // =========================================================

    public string ActiveTab { get; set; } = "generalPayrollTab";

    // =========================================================
    // LOAD SETTINGS
    // =========================================================

    public async Task<IActionResult> OnGetAsync(string? tab)
    {
        ActiveTab = string.IsNullOrWhiteSpace(tab) ? "generalPayrollTab" : tab;

        var setup = await _context
            .PayrollSetup.Include(x => x.PcbTaxBrackets)
            .FirstOrDefaultAsync();

        if (setup == null)
        {
            Input = new InputModel();
        }
        else
        {
            Input = new InputModel
            {
                // =================================================
                // GENERAL
                // =================================================

                IncompleteMonthBasis = setup.IncompleteMonthBasis,
                IncompleteMonthFixedDays = setup.IncompleteMonthFixedDays,

                NormalHoursPerDay = setup.NormalHoursPerDay,

                OrdinaryRateBasis = setup.OrdinaryRateBasis,
                OrdinaryRateFixedDays = setup.OrdinaryRateFixedDays,

                OtEpfApplicable = setup.OtEpfApplicable ?? true,
                OtEligibleWage = setup.OtEligibleWage,

                OtPcbApplicable = setup.OtPcbApplicable ?? true,

                OtRateNormalDay = setup.OtRateNormalDay,
                OtRatePublicHoliday = setup.OtRatePublicHoliday,
                OtRateRestDay = setup.OtRateRestDay,

                PublicHolidayWorkedDays = setup.PublicHolidayWorkedDays,

                RestDayFullDayFactor = setup.RestDayFullDayFactor,
                RestDayHalfDayFactor = setup.RestDayHalfDayFactor,

                UnpaidLeaveBasis = setup.UnpaidLeaveBasis,
                UnpaidLeaveFixedDays = setup.UnpaidLeaveFixedDays,

                WorkingDaysPerMonth = setup.WorkingDaysPerMonth,
                WorkingHoursPerDay = setup.WorkingHoursPerDay,

                // =================================================
                // EPF
                // =================================================

                EpfEmployeeRate = setup.EpfEmployeeRate,
                EpfEmployerRateBelowThreshold = setup.EpfEmployerRateBelowThreshold,

                EpfEmployerRateAboveThreshold = setup.EpfEmployerRateAboveThreshold,

                EpfEmployerRateThreshold = setup.EpfEmployerRateThreshold,

                EpfPercentageCalculationThreshold = setup.EpfPercentageCalculationThreshold,

                // =================================================
                // SOCSO
                // =================================================

                SocsoEmployeeRate = setup.SocsoEmployeeRate,
                SocsoEmployerRate = setup.SocsoEmployerRate,
                SocsoWageCeiling = setup.SocsoWageCeiling,

                // =================================================
                // EIS
                // =================================================

                EisEmployeeRate = setup.EisEmployeeRate,
                EisEmployerRate = setup.EisEmployerRate,
                EisWageCeiling = setup.EisWageCeiling,

                // =================================================
                // PCB
                // =================================================

                PcbIndividualRelief = setup.PcbIndividualRelief,
                PcbEpfReliefLimit = setup.PcbEpfReliefLimit,
                PcbMinimumAmount = setup.PcbMinimumAmount,
                PcbRoundingUnit = setup.PcbRoundingUnit,
                PcbSpecificationVersion = setup.PcbSpecificationVersion,
            };
        }

        var companyId = _companyContext.RequireCompanyId();
        var schedule = await _workingCalendar.GetScheduleAsync(companyId);
        Input.MondayWorking = schedule.GetValueOrDefault(DayOfWeek.Monday)?.IsWorkingDay ?? true;
        Input.TuesdayWorking = schedule.GetValueOrDefault(DayOfWeek.Tuesday)?.IsWorkingDay ?? true;
        Input.WednesdayWorking =
            schedule.GetValueOrDefault(DayOfWeek.Wednesday)?.IsWorkingDay ?? true;
        Input.ThursdayWorking =
            schedule.GetValueOrDefault(DayOfWeek.Thursday)?.IsWorkingDay ?? true;
        Input.FridayWorking = schedule.GetValueOrDefault(DayOfWeek.Friday)?.IsWorkingDay ?? true;
        Input.SaturdayWorking =
            schedule.GetValueOrDefault(DayOfWeek.Saturday)?.IsWorkingDay ?? false;
        Input.SundayWorking = schedule.GetValueOrDefault(DayOfWeek.Sunday)?.IsWorkingDay ?? false;

        return Page();
    }

    // =========================================================
    // SAVE SETTINGS
    // =========================================================
    //
    // section:
    // general
    // epf
    // socso
    // pcb
    // eis
    //
    // Only the selected section is updated.
    // =========================================================

    public async Task<IActionResult> OnPostSaveAsync(string section)
    {
        if (!ModelState.IsValid)
        {
            ActiveTab = GetTabFromSection(section);

            TempData["Error"] = "Invalid data submitted. Please check the values.";

            return Page();
        }

        var setup = await _context.PayrollSetup.FirstOrDefaultAsync();

        var isNewSetup = setup == null;

        var oldValues =
            setup == null ? new Dictionary<string, object?>() : CapturePayrollSetupValues(setup);
        // ---------------------------------------------------------
        // Create setup record if none exists
        // ---------------------------------------------------------

        if (setup == null)
        {
            setup = new PayrollSetup();

            _context.PayrollSetup.Add(setup);
        }

        // =========================================================
        // GENERAL PAYROLL SETTINGS
        // =========================================================

        if (section == "general")
        {
            setup.IncompleteMonthBasis = Input.IncompleteMonthBasis;

            setup.IncompleteMonthFixedDays = Input.IncompleteMonthFixedDays;

            setup.NormalHoursPerDay = Input.NormalHoursPerDay;

            setup.OrdinaryRateBasis = Input.OrdinaryRateBasis;

            setup.OrdinaryRateFixedDays = Input.OrdinaryRateFixedDays;

            setup.OtEpfApplicable = Input.OtEpfApplicable;

            setup.OtEligibleWage = Input.OtEligibleWage;

            setup.OtPcbApplicable = Input.OtPcbApplicable;

            setup.OtRateNormalDay = Input.OtRateNormalDay;

            setup.OtRatePublicHoliday = Input.OtRatePublicHoliday;

            setup.OtRateRestDay = Input.OtRateRestDay;

            setup.PublicHolidayWorkedDays = Input.PublicHolidayWorkedDays;

            setup.RestDayFullDayFactor = Input.RestDayFullDayFactor;

            setup.RestDayHalfDayFactor = Input.RestDayHalfDayFactor;

            setup.UnpaidLeaveBasis = Input.UnpaidLeaveBasis;

            setup.UnpaidLeaveFixedDays = Input.UnpaidLeaveFixedDays;

            setup.WorkingDaysPerMonth = Input.WorkingDaysPerMonth;

            setup.WorkingHoursPerDay = Input.WorkingHoursPerDay;
        }
        // =========================================================
        // EPF
        // =========================================================

        else if (section == "epf")
        {
            setup.EpfEmployeeRate = Input.EpfEmployeeRate;

            setup.EpfEmployerRateBelowThreshold = Input.EpfEmployerRateBelowThreshold;

            setup.EpfEmployerRateAboveThreshold = Input.EpfEmployerRateAboveThreshold;

            setup.EpfEmployerRateThreshold = Input.EpfEmployerRateThreshold;

            setup.EpfPercentageCalculationThreshold = Input.EpfPercentageCalculationThreshold;
        }
        // =========================================================
        // SOCSO
        // =========================================================

        else if (section == "socso")
        {
            setup.SocsoEmployeeRate = Input.SocsoEmployeeRate;

            setup.SocsoEmployerRate = Input.SocsoEmployerRate;

            setup.SocsoWageCeiling = Input.SocsoWageCeiling;
        }
        // =========================================================
        // PCB
        // =========================================================

        else if (section == "pcb")
        {
            setup.PcbIndividualRelief = Input.PcbIndividualRelief;

            setup.PcbEpfReliefLimit = Input.PcbEpfReliefLimit;

            setup.PcbMinimumAmount = Input.PcbMinimumAmount;

            setup.PcbRoundingUnit = Input.PcbRoundingUnit;

            setup.PcbSpecificationVersion = Input.PcbSpecificationVersion;
        }
        // =========================================================
        // EIS
        // =========================================================

        else if (section == "eis")
        {
            setup.EisEmployeeRate = Input.EisEmployeeRate;

            setup.EisEmployerRate = Input.EisEmployerRate;

            setup.EisWageCeiling = Input.EisWageCeiling;
        }
        else if (section == "bonus")
        {
            if (
                Input.BonusCalculationMethod
                is not ("FixedAmount" or "PercentageOfSalary" or "MonthsOfSalary")
            )
            {
                ModelState.AddModelError(
                    "Input.BonusCalculationMethod",
                    "Select a valid bonus calculation method."
                );

                ActiveTab = "bonusTab";
              //  await OnPostSaveAsync(); // Use your existing page-data loader.
                return Page();
            }

            setup.BonusEnabled = Input.BonusEnabled;
            setup.BonusCalculationMethod = Input.BonusCalculationMethod;
            setup.BonusDefaultAmount = Input.BonusDefaultAmount;
            setup.BonusPercentage = Input.BonusPercentage;
            setup.BonusSalaryMonths = Input.BonusSalaryMonths;
            setup.BonusMinimumServiceMonths = Input.BonusMinimumServiceMonths;
            setup.BonusProrateForIncompleteYear = Input.BonusProrateForIncompleteYear;
            setup.BonusRequireApproval = Input.BonusRequireApproval;
        }
        // =========================================================
        // INVALID SECTION
        // =========================================================

        else
        {
            TempData["Error"] = "Invalid payroll setup section.";

            return RedirectToPage();
        }

        // =========================================================
        // AUDIT INFORMATION
        // =========================================================
        var newValues = CapturePayrollSetupValues(setup);

        var changes = BuildAuditChanges(oldValues, newValues);

        setup.LastUpdatedAt = DateTime.UtcNow;
        setup.LastUpdatedBy = User.Identity?.Name;
        // =========================================================
        // SAVE
        // =========================================================

        try
        {
            await _context.SaveChangesAsync();

            if (changes.Count > 0)
            {
                _audit.RecordChanges(
                    "PayrollSetup",
                    AuditAction.Update,
                    setup.Id,
                    $"Updated payroll setup ({section}).",
                    section,
                    changes
                );

                await _context.SaveChangesAsync();
            }

            TempData["Success"] = "Payroll setup saved successfully.";

            return RedirectToPage(new { tab = GetTabFromSection(section) });
        }
        catch (Exception)
        {
            TempData["Error"] = "Unable to save payroll setup.";

            ActiveTab = GetTabFromSection(section);

            return Page();
        }
    }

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

    // =========================================================
    // CONVERT SECTION TO TAB ID
    // =========================================================

    private static Dictionary<string, object?> CapturePayrollSetupValues(PayrollSetup setup)
    {
        return new Dictionary<string, object?>
        {
            [nameof(PayrollSetup.IncompleteMonthBasis)] = setup.IncompleteMonthBasis,

            [nameof(PayrollSetup.IncompleteMonthFixedDays)] = setup.IncompleteMonthFixedDays,

            [nameof(PayrollSetup.NormalHoursPerDay)] = setup.NormalHoursPerDay,

            [nameof(PayrollSetup.OrdinaryRateBasis)] = setup.OrdinaryRateBasis,

            [nameof(PayrollSetup.OrdinaryRateFixedDays)] = setup.OrdinaryRateFixedDays,

            [nameof(PayrollSetup.OtEpfApplicable)] = setup.OtEpfApplicable,

            [nameof(PayrollSetup.OtEligibleWage)] = setup.OtEligibleWage,

            [nameof(PayrollSetup.OtPcbApplicable)] = setup.OtPcbApplicable,

            [nameof(PayrollSetup.OtRateNormalDay)] = setup.OtRateNormalDay,

            [nameof(PayrollSetup.OtRatePublicHoliday)] = setup.OtRatePublicHoliday,

            [nameof(PayrollSetup.OtRateRestDay)] = setup.OtRateRestDay,

            [nameof(PayrollSetup.PublicHolidayWorkedDays)] = setup.PublicHolidayWorkedDays,

            [nameof(PayrollSetup.RestDayFullDayFactor)] = setup.RestDayFullDayFactor,

            [nameof(PayrollSetup.RestDayHalfDayFactor)] = setup.RestDayHalfDayFactor,

            [nameof(PayrollSetup.UnpaidLeaveBasis)] = setup.UnpaidLeaveBasis,

            [nameof(PayrollSetup.UnpaidLeaveFixedDays)] = setup.UnpaidLeaveFixedDays,

            [nameof(PayrollSetup.WorkingDaysPerMonth)] = setup.WorkingDaysPerMonth,

            [nameof(PayrollSetup.WorkingHoursPerDay)] = setup.WorkingHoursPerDay,

            [nameof(PayrollSetup.EpfEmployeeRate)] = setup.EpfEmployeeRate,

            [nameof(PayrollSetup.EpfEmployerRateBelowThreshold)] =
                setup.EpfEmployerRateBelowThreshold,

            [nameof(PayrollSetup.EpfEmployerRateAboveThreshold)] =
                setup.EpfEmployerRateAboveThreshold,

            [nameof(PayrollSetup.EpfEmployerRateThreshold)] = setup.EpfEmployerRateThreshold,

            [nameof(PayrollSetup.EpfPercentageCalculationThreshold)] =
                setup.EpfPercentageCalculationThreshold,

            [nameof(PayrollSetup.SocsoEmployeeRate)] = setup.SocsoEmployeeRate,

            [nameof(PayrollSetup.SocsoEmployerRate)] = setup.SocsoEmployerRate,

            [nameof(PayrollSetup.SocsoWageCeiling)] = setup.SocsoWageCeiling,

            [nameof(PayrollSetup.EisEmployeeRate)] = setup.EisEmployeeRate,

            [nameof(PayrollSetup.EisEmployerRate)] = setup.EisEmployerRate,

            [nameof(PayrollSetup.EisWageCeiling)] = setup.EisWageCeiling,

            [nameof(PayrollSetup.PcbIndividualRelief)] = setup.PcbIndividualRelief,

            [nameof(PayrollSetup.PcbEpfReliefLimit)] = setup.PcbEpfReliefLimit,

            [nameof(PayrollSetup.PcbMinimumAmount)] = setup.PcbMinimumAmount,

            [nameof(PayrollSetup.PcbRoundingUnit)] = setup.PcbRoundingUnit,

            [nameof(PayrollSetup.PcbSpecificationVersion)] = setup.PcbSpecificationVersion,
        };
    }

    private static List<AuditChange> BuildAuditChanges(
        IReadOnlyDictionary<string, object?> oldValues,
        IReadOnlyDictionary<string, object?> newValues
    )
    {
        var changes = new List<AuditChange>();

        foreach (var key in newValues.Keys)
        {
            oldValues.TryGetValue(key, out var oldValue);
            var newValue = newValues[key];

            if (ValuesEqual(oldValue, newValue))
                continue;

            changes.Add(
                new AuditChange
                {
                    Field = key,
                    OldValue = oldValue,
                    NewValue = newValue,
                }
            );
        }

        return changes;
    }

    private static bool ValuesEqual(object? oldValue, object? newValue)
    {
        if (oldValue == null && newValue == null)
            return true;

        if (oldValue == null || newValue == null)
            return false;

        return string.Equals(
            Convert.ToString(oldValue, System.Globalization.CultureInfo.InvariantCulture),
            Convert.ToString(newValue, System.Globalization.CultureInfo.InvariantCulture),
            StringComparison.Ordinal
        );
    }

    private static string GetTabFromSection(string section)
    {
        return section switch
        {
            "epf" => "epfTab",
            "socso" => "socsoTab",
            "pcb" => "pcbTab",
            "eis" => "eisTab",
            _ => "generalPayrollTab",
        };
    }

    // =========================================================
    // INPUT MODEL
    // =========================================================

    public class InputModel
    {
        // =====================================================
        // GENERAL
        // =====================================================

        public string IncompleteMonthBasis { get; set; } = "CalendarDays";

        public int? IncompleteMonthFixedDays { get; set; } = 26;

        public int? NormalHoursPerDay { get; set; } = 8;

        public string OrdinaryRateBasis { get; set; } = "Fixed";

        public int? OrdinaryRateFixedDays { get; set; } = 26;

        public bool OtEpfApplicable { get; set; } = true;

        public decimal? OtEligibleWage { get; set; } = 4000m;

        public bool OtPcbApplicable { get; set; } = true;

        public decimal? OtRateNormalDay { get; set; } = 1.50m;

        public decimal? OtRatePublicHoliday { get; set; } = 3.00m;

        public decimal? OtRateRestDay { get; set; } = 2.00m;

        public decimal? PublicHolidayWorkedDays { get; set; } = 2.00m;

        public decimal? RestDayFullDayFactor { get; set; } = 1.00m;

        public decimal? RestDayHalfDayFactor { get; set; } = 0.50m;

        public string UnpaidLeaveBasis { get; set; } = "StatutoryIncompleteMonth";

        public int? UnpaidLeaveFixedDays { get; set; } = 26;

        public decimal WorkingDaysPerMonth { get; set; } = 26m;

        public decimal WorkingHoursPerDay { get; set; } = 8m;

        // Company-specific weekly working calendar
        public bool MondayWorking { get; set; } = true;
        public bool TuesdayWorking { get; set; } = true;
        public bool WednesdayWorking { get; set; } = true;
        public bool ThursdayWorking { get; set; } = true;
        public bool FridayWorking { get; set; } = true;
        public bool SaturdayWorking { get; set; } = false;
        public bool SundayWorking { get; set; } = false;

        // =====================================================
        // EPF
        // =====================================================

        public decimal EpfEmployeeRate { get; set; } = 0.11m;

        public decimal EpfEmployerRateBelowThreshold { get; set; } = 0.13m;

        public decimal EpfEmployerRateAboveThreshold { get; set; } = 0.12m;

        public decimal EpfEmployerRateThreshold { get; set; } = 5000m;

        public decimal EpfPercentageCalculationThreshold { get; set; } = 20000m;

        // =====================================================
        // SOCSO
        // =====================================================

        public decimal SocsoEmployeeRate { get; set; } = 0.005m;

        public decimal SocsoEmployerRate { get; set; } = 0.0175m;

        public decimal SocsoWageCeiling { get; set; } = 6000m;

        // =====================================================
        // EIS
        // =====================================================

        public decimal EisEmployeeRate { get; set; } = 0.002m;

        public decimal EisEmployerRate { get; set; } = 0.002m;

        public decimal EisWageCeiling { get; set; } = 6000m;

        // =====================================================
        // PCB
        // =====================================================

        public decimal PcbIndividualRelief { get; set; } = 9000m;

        public decimal PcbEpfReliefLimit { get; set; } = 4000m;

        public decimal PcbMinimumAmount { get; set; } = 10m;

        public decimal PcbRoundingUnit { get; set; } = 0.05m;

        public string PcbSpecificationVersion { get; set; } = "2026";

        //Bonus
        [Required]
        public bool BonusEnabled { get; set; } = true;

        [Required, MaxLength(30)]
        public string BonusCalculationMethod { get; set; } = "MonthsOfSalary";

        [Range(typeof(decimal), "0", "999999999.99")]
        public decimal BonusDefaultAmount { get; set; }

        [Range(typeof(decimal), "0", "1000")]
        public decimal BonusPercentage { get; set; }

        [Range(typeof(decimal), "0", "24")]
        public decimal BonusSalaryMonths { get; set; } = 1m;

        [Range(0, 600)]
        public int BonusMinimumServiceMonths { get; set; } = 3;

        public bool BonusProrateForIncompleteYear { get; set; } = true;

        public bool BonusRequireApproval { get; set; } = true;
    }

    public class PcbBracketInput
    {
        public int Id { get; set; }

        public int BracketOrder { get; set; }

        public decimal LowerLimit { get; set; }

        public decimal UpperLimit { get; set; }

        public decimal TaxRate { get; set; }

        public bool IsActive { get; set; } = true;
    }
}
