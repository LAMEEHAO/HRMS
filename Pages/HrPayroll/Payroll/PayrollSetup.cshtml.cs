using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HQHRMS.Data;
using HQHRMS.Models;

namespace HQHRMS.Pages.HrPayroll.Setup;

public class PayrollSetupModel : PageModel
{
    private readonly HrmsDbContext _context;

    public PayrollSetupModel(HrmsDbContext context)
    {
        _context = context;
    }

    [BindProperty]
    public PayrollSetupInputModel Input { get; set; } = new();

    [TempData]
    public string? Message { get; set; }

    [TempData]
    public bool IsSuccess { get; set; }

    public async Task OnGetAsync()
    {
        // Fetch existing settings record or initialize with defaults
        var settings = await _context.PayrollSetup.FirstOrDefaultAsync();

        if (settings != null)
        {
            Input = new PayrollSetupInputModel
            {
                IncompleteMonthBasis = settings.IncompleteMonthBasis ?? "CalendarDays",
                IncompleteMonthFixedDays = settings.IncompleteMonthFixedDays ?? 26,
                NormalHoursPerDay = settings.NormalHoursPerDay ?? 8,
                OrdinaryRateBasis = settings.OrdinaryRateBasis ?? "Fixed",
                OrdinaryRateFixedDays = settings.OrdinaryRateFixedDays ?? 26,
                OtEpfApplicable = settings.OtEpfApplicable ?? true,
                OtEligibleWage = settings.OtEligibleWage ?? 4000m,
                OtPcbApplicable = settings.OtPcbApplicable ?? true,
                OtRateNormalDay = settings.OtRateNormalDay ?? 1.5m,
                OtRatePublicHoliday = settings.OtRatePublicHoliday ?? 3.0m,
                OtRateRestDay = settings.OtRateRestDay ?? 2.0m,
                PublicHolidayWorkedDays = settings.PublicHolidayWorkedDays ?? 2.0m,
                RestDayFullDayFactor = settings.RestDayFullDayFactor ?? 1.0m,
                RestDayHalfDayFactor = settings.RestDayHalfDayFactor ?? 0.5m,
                UnpaidLeaveBasis = settings.UnpaidLeaveBasis ?? "CalendarDays",
                UnpaidLeaveFixedDays = settings.UnpaidLeaveFixedDays ?? 26
            };
        }
    }

    // Save single setting or save all
    public async Task<IActionResult> OnPostSaveAsync(string? settingKey = null)
    {
        if (!ModelState.IsValid)
        {
            IsSuccess = false;
            Message = "Please resolve validation errors before saving.";
            return Page();
        }

        var settings = await _context.PayrollSetup.FirstOrDefaultAsync();

        if (settings == null)
        {
            settings = new PayrollSetup();
            _context.PayrollSetup.Add(settings);
        }

        // Map Input to Entity
        settings.IncompleteMonthBasis = Input.IncompleteMonthBasis;
        settings.IncompleteMonthFixedDays = Input.IncompleteMonthFixedDays;
        settings.NormalHoursPerDay = Input.NormalHoursPerDay;
        settings.OrdinaryRateBasis = Input.OrdinaryRateBasis;
        settings.OrdinaryRateFixedDays = Input.OrdinaryRateFixedDays;
        settings.OtEpfApplicable = Input.OtEpfApplicable;
        settings.OtEligibleWage = Input.OtEligibleWage;
        settings.OtPcbApplicable = Input.OtPcbApplicable;
        settings.OtRateNormalDay = Input.OtRateNormalDay;
        settings.OtRatePublicHoliday = Input.OtRatePublicHoliday;
        settings.OtRateRestDay = Input.OtRateRestDay;
        settings.PublicHolidayWorkedDays = Input.PublicHolidayWorkedDays;
        settings.RestDayFullDayFactor = Input.RestDayFullDayFactor;
        settings.RestDayHalfDayFactor = Input.RestDayHalfDayFactor;
        settings.UnpaidLeaveBasis = Input.UnpaidLeaveBasis;
        settings.UnpaidLeaveFixedDays = Input.UnpaidLeaveFixedDays;

        await _context.SaveChangesAsync();

        IsSuccess = true;
        Message = string.IsNullOrEmpty(settingKey) 
            ? "Payroll settings saved successfully!" 
            : $"Setting [{settingKey}] updated successfully!";

        return RedirectToPage();
    }

    public class PayrollSetupInputModel
    {
        [Required]
        public string IncompleteMonthBasis { get; set; } = "CalendarDays";

        [Range(1, 31)]
        public int IncompleteMonthFixedDays { get; set; } = 26;

        [Range(1, 12)]
        public int NormalHoursPerDay { get; set; } = 8;

        [Required]
        public string OrdinaryRateBasis { get; set; } = "Fixed";

        [Range(1, 31)]
        public int OrdinaryRateFixedDays { get; set; } = 26;

        public bool OtEpfApplicable { get; set; } = true;

        [Range(0, 100000)]
        public decimal OtEligibleWage { get; set; } = 4000m;

        public bool OtPcbApplicable { get; set; } = true;

        [Range(1.0, 5.0)]
        public decimal OtRateNormalDay { get; set; } = 1.5m;

        [Range(1.0, 5.0)]
        public decimal OtRatePublicHoliday { get; set; } = 3.0m;

        [Range(1.0, 5.0)]
        public decimal OtRateRestDay { get; set; } = 2.0m;

        [Range(0.0, 4.0)]
        public decimal PublicHolidayWorkedDays { get; set; } = 2.0m;

        [Range(0.0, 3.0)]
        public decimal RestDayFullDayFactor { get; set; } = 1.0m;

        [Range(0.0, 2.0)]
        public decimal RestDayHalfDayFactor { get; set; } = 0.5m;

        [Required]
        public string UnpaidLeaveBasis { get; set; } = "CalendarDays";

        [Range(1, 31)]
        public int UnpaidLeaveFixedDays { get; set; } = 26;
    }
}