using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Payroll;

public class PayrollSetupModel : PageModel
{
    private readonly HrmsDbContext _context;

    public PayrollSetupModel(HrmsDbContext context)
    {
        _context = context;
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

        setup.LastUpdatedAt = DateTime.UtcNow;
        setup.LastUpdatedBy = User.Identity?.Name;

        // =========================================================
        // SAVE
        // =========================================================

        try
        {
            await _context.SaveChangesAsync();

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
    // CONVERT SECTION TO TAB ID
    // =========================================================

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

        public string UnpaidLeaveBasis { get; set; } = "CalendarDays";

        public int? UnpaidLeaveFixedDays { get; set; } = 26;

        public decimal WorkingDaysPerMonth { get; set; } = 26m;

        public decimal WorkingHoursPerDay { get; set; } = 8m;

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
