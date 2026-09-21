using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Data;
using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.PayrollSetups;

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


    // =========================================================
    // LOAD SETTINGS
    // =========================================================

    public async Task<IActionResult> OnGetAsync()
    {
        var settings = await _context.PayrollSetup
            .FirstOrDefaultAsync();

        if (settings == null)
        {
            Input = new InputModel();
        }
        else
        {
            Input = new InputModel
            {
                // General
                IncompleteMonthBasis =
                    settings.IncompleteMonthBasis,

                IncompleteMonthFixedDays =
                    settings.IncompleteMonthFixedDays,

                NormalHoursPerDay =
                    settings.NormalHoursPerDay,

                OrdinaryRateBasis =
                    settings.OrdinaryRateBasis,

                OrdinaryRateFixedDays =
                    settings.OrdinaryRateFixedDays,

                OtEpfApplicable =
                    settings.OtEpfApplicable ?? true,

                OtEligibleWage =
                    settings.OtEligibleWage,

                OtPcbApplicable =
                    settings.OtPcbApplicable ?? true,

                OtRateNormalDay =
                    settings.OtRateNormalDay,

                OtRatePublicHoliday =
                    settings.OtRatePublicHoliday,

                OtRateRestDay =
                    settings.OtRateRestDay,

                PublicHolidayWorkedDays =
                    settings.PublicHolidayWorkedDays,

                RestDayFullDayFactor =
                    settings.RestDayFullDayFactor,

                RestDayHalfDayFactor =
                    settings.RestDayHalfDayFactor,

                UnpaidLeaveBasis =
                    settings.UnpaidLeaveBasis,

                UnpaidLeaveFixedDays =
                    settings.UnpaidLeaveFixedDays,

                WorkingDaysPerMonth =
                    settings.WorkingDaysPerMonth,

                WorkingHoursPerDay =
                    settings.WorkingHoursPerDay,


                // EPF
                EpfEmployeeRate =
                    settings.EpfEmployeeRate,

                EpfEmployerRateBelowThreshold =
                    settings.EpfEmployerRateBelowThreshold,

                EpfEmployerRateAboveThreshold =
                    settings.EpfEmployerRateAboveThreshold,

                EpfEmployerRateThreshold =
                    settings.EpfEmployerRateThreshold,

                EpfPercentageCalculationThreshold =
                    settings.EpfPercentageCalculationThreshold,


                // SOCSO
                SocsoEmployeeRate =
                    settings.SocsoEmployeeRate,

                SocsoEmployerRate =
                    settings.SocsoEmployerRate,

                SocsoWageCeiling =
                    settings.SocsoWageCeiling,


                // EIS
                EisEmployeeRate =
                    settings.EisEmployeeRate,

                EisEmployerRate =
                    settings.EisEmployerRate,

                EisWageCeiling =
                    settings.EisWageCeiling,


                // PCB
                PcbIndividualRelief =
                    settings.PcbIndividualRelief,

                PcbEpfReliefLimit =
                    settings.PcbEpfReliefLimit,

                PcbMinimumAmount =
                    settings.PcbMinimumAmount,

                PcbRoundingUnit =
                    settings.PcbRoundingUnit,

                PcbSpecificationVersion =
                    settings.PcbSpecificationVersion
            };
        }

        return Page();
    }


    // =========================================================
    // SAVE SETTINGS
    // =========================================================

    public async Task<IActionResult> OnPostSaveAsync(
        string? settingKey)
    {
        var settings = await _context.PayrollSetup
            .FirstOrDefaultAsync();

        // -----------------------------------------------------
        // Create settings record if none exists
        // -----------------------------------------------------

        if (settings == null)
        {
            settings = new PayrollSetup();

            _context.PayrollSetup.Add(settings);
        }


        // =====================================================
        // GENERAL SETTINGS
        // =====================================================

        settings.IncompleteMonthBasis =
            Input.IncompleteMonthBasis;

        settings.IncompleteMonthFixedDays =
            Input.IncompleteMonthFixedDays;

        settings.NormalHoursPerDay =
            Input.NormalHoursPerDay;

        settings.OrdinaryRateBasis =
            Input.OrdinaryRateBasis;

        settings.OrdinaryRateFixedDays =
            Input.OrdinaryRateFixedDays;

        settings.OtEpfApplicable =
            Input.OtEpfApplicable;

        settings.OtEligibleWage =
            Input.OtEligibleWage;

        settings.OtPcbApplicable =
            Input.OtPcbApplicable;

        settings.OtRateNormalDay =
            Input.OtRateNormalDay;

        settings.OtRatePublicHoliday =
            Input.OtRatePublicHoliday;

        settings.OtRateRestDay =
            Input.OtRateRestDay;

        settings.PublicHolidayWorkedDays =
            Input.PublicHolidayWorkedDays;

        settings.RestDayFullDayFactor =
            Input.RestDayFullDayFactor;

        settings.RestDayHalfDayFactor =
            Input.RestDayHalfDayFactor;

        settings.UnpaidLeaveBasis =
            Input.UnpaidLeaveBasis;

        settings.UnpaidLeaveFixedDays =
            Input.UnpaidLeaveFixedDays;

        settings.WorkingDaysPerMonth =
            Input.WorkingDaysPerMonth;

        settings.WorkingHoursPerDay =
            Input.WorkingHoursPerDay;


        // =====================================================
        // EPF
        // =====================================================

        settings.EpfEmployeeRate =
            Input.EpfEmployeeRate;

        settings.EpfEmployerRateBelowThreshold =
            Input.EpfEmployerRateBelowThreshold;

        settings.EpfEmployerRateAboveThreshold =
            Input.EpfEmployerRateAboveThreshold;

        settings.EpfEmployerRateThreshold =
            Input.EpfEmployerRateThreshold;

        settings.EpfPercentageCalculationThreshold =
            Input.EpfPercentageCalculationThreshold;


        // =====================================================
        // SOCSO
        // =====================================================

        settings.SocsoEmployeeRate =
            Input.SocsoEmployeeRate;

        settings.SocsoEmployerRate =
            Input.SocsoEmployerRate;

        settings.SocsoWageCeiling =
            Input.SocsoWageCeiling;


        // =====================================================
        // EIS
        // =====================================================

        settings.EisEmployeeRate =
            Input.EisEmployeeRate;

        settings.EisEmployerRate =
            Input.EisEmployerRate;

        settings.EisWageCeiling =
            Input.EisWageCeiling;


        // =====================================================
        // PCB
        // =====================================================

        settings.PcbIndividualRelief =
            Input.PcbIndividualRelief;

        settings.PcbEpfReliefLimit =
            Input.PcbEpfReliefLimit;

        settings.PcbMinimumAmount =
            Input.PcbMinimumAmount;

        settings.PcbRoundingUnit =
            Input.PcbRoundingUnit;

        settings.PcbSpecificationVersion =
            Input.PcbSpecificationVersion;


        // =====================================================
        // AUDIT INFORMATION
        // =====================================================

        settings.LastUpdatedAt =
            DateTime.UtcNow;

        settings.LastUpdatedBy =
            User.Identity?.Name;


        // =====================================================
        // SAVE
        // =====================================================

        try
        {
            await _context.SaveChangesAsync();

            TempData["Success"] =
                "Payroll settings saved successfully.";
        }
        catch (Exception)
        {
            TempData["Error"] =
                "Unable to save payroll settings.";
        }


        return RedirectToPage();
    }


    // =========================================================
    // INPUT MODEL
    // =========================================================

    public class InputModel
    {
        // =====================================================
        // GENERAL
        // =====================================================

        public string IncompleteMonthBasis { get; set; }
            = "CalendarDays";

        public int? IncompleteMonthFixedDays { get; set; }
            = 26;

        public int? NormalHoursPerDay { get; set; }
            = 8;

        public string OrdinaryRateBasis { get; set; }
            = "Fixed";

        public int? OrdinaryRateFixedDays { get; set; }
            = 26;

        public bool OtEpfApplicable { get; set; }
            = true;

        public decimal? OtEligibleWage { get; set; }
            = 4000m;

        public bool OtPcbApplicable { get; set; }
            = true;

        public decimal? OtRateNormalDay { get; set; }
            = 1.50m;

        public decimal? OtRatePublicHoliday { get; set; }
            = 3.00m;

        public decimal? OtRateRestDay { get; set; }
            = 2.00m;

        public decimal? PublicHolidayWorkedDays { get; set; }
            = 2.00m;

        public decimal? RestDayFullDayFactor { get; set; }
            = 1.00m;

        public decimal? RestDayHalfDayFactor { get; set; }
            = 0.50m;

        public string UnpaidLeaveBasis { get; set; }
            = "CalendarDays";

        public int? UnpaidLeaveFixedDays { get; set; }
            = 26;

        public decimal WorkingDaysPerMonth { get; set; }
            = 26m;

        public decimal WorkingHoursPerDay { get; set; }
            = 8m;


        // =====================================================
        // EPF
        // =====================================================

        public decimal EpfEmployeeRate { get; set; }
            = 0.11m;

        public decimal EpfEmployerRateBelowThreshold { get; set; }
            = 0.13m;

        public decimal EpfEmployerRateAboveThreshold { get; set; }
            = 0.12m;

        public decimal EpfEmployerRateThreshold { get; set; }
            = 5000m;

        public decimal EpfPercentageCalculationThreshold { get; set; }
            = 20000m;


        // =====================================================
        // SOCSO
        // =====================================================

        public decimal SocsoEmployeeRate { get; set; }
            = 0.005m;

        public decimal SocsoEmployerRate { get; set; }
            = 0.0175m;

        public decimal SocsoWageCeiling { get; set; }
            = 6000m;


        // =====================================================
        // EIS
        // =====================================================

        public decimal EisEmployeeRate { get; set; }
            = 0.002m;

        public decimal EisEmployerRate { get; set; }
            = 0.002m;

        public decimal EisWageCeiling { get; set; }
            = 6000m;


        // =====================================================
        // PCB
        // =====================================================

        public decimal PcbIndividualRelief { get; set; }
            = 9000m;

        public decimal PcbEpfReliefLimit { get; set; }
            = 4000m;

        public decimal PcbMinimumAmount { get; set; }
            = 10m;

        public decimal PcbRoundingUnit { get; set; }
            = 0.05m;

        public string PcbSpecificationVersion { get; set; }
            = "2026";
    }
}