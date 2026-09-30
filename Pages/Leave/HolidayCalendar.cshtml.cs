using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Data;
using HrmsLogin.Models;

namespace HrmsLogin.Pages.HolidayCalendar;

public class HolidayCalendarModel : PageModel
{
    private readonly HrmsDbContext _context;

    public HolidayCalendarModel(HrmsDbContext context)
    {
        _context = context;
    }

    public List<PublicHoliday> Holidays { get; set; } = new();

    [BindProperty]
    public HolidayInputModel Input { get; set; } = new();

    public int SelectedYear { get; set; }

    public int SelectedMonth { get; set; }

    public string MonthYear =>
        new DateTime(
            SelectedYear,
            SelectedMonth,
            1
        ).ToString("MMMM yyyy");

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public bool IsSuccess { get; set; } = true;


    // =========================================================
    // HOLIDAY INPUT
    // =========================================================

    public class HolidayInputModel
    {
        public string Name { get; set; } = string.Empty;

        public DateTime Date { get; set; } = DateTime.Today;

        public string ApplicableState { get; set; } = "ALL";

        public bool IsPaid { get; set; } = true;

        public bool IsRecurringYearly { get; set; } = false;
    }


    // =========================================================
    // GET
    // =========================================================

    public async Task OnGetAsync(
        int? year,
        int? month)
    {
        SelectedYear = year ?? DateTime.Today.Year;

        SelectedMonth = month ?? DateTime.Today.Month;

        // Safety check
        if (SelectedMonth < 1 || SelectedMonth > 12)
        {
            SelectedMonth = DateTime.Today.Month;
        }

        Holidays = await _context.PublicHolidays
            .OrderBy(h => h.Date)
            .ToListAsync();
    }


    // =========================================================
    // ADD HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostAddAsync()
    {
        SelectedYear = Input.Date.Year;

        SelectedMonth = Input.Date.Month;

        if (!ModelState.IsValid)
        {
            StatusMessage = "Invalid holiday input data.";

            IsSuccess = false;

            await LoadHolidays();

            return Page();
        }


        var defaultCompany =
            await _context.Companies.FirstOrDefaultAsync();

        if (defaultCompany == null)
        {
            StatusMessage =
                "No company configured in system.";

            IsSuccess = false;

            return RedirectToPage(
                new
                {
                    year = SelectedYear,
                    month = SelectedMonth
                });
        }


        var holiday = new PublicHoliday
        {
            CompanyId = defaultCompany.Id,

            Name = Input.Name,

            Date = Input.Date,

            ApplicableState =
                Input.ApplicableState,

            IsPaid = Input.IsPaid,

            IsRecurringYearly =
                Input.IsRecurringYearly
        };


        _context.PublicHolidays.Add(holiday);

        await _context.SaveChangesAsync();


        StatusMessage =
            $"Holiday '{holiday.Name}' added successfully!";

        IsSuccess = true;


        return RedirectToPage(
            new
            {
                year = holiday.Date.Year,
                month = holiday.Date.Month
            });
    }


    // =========================================================
    // EDIT HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostEditAsync(Guid id)
    {
        var holiday =
            await _context.PublicHolidays
                .FirstOrDefaultAsync(h => h.Id == id);

        if (holiday == null)
        {
            StatusMessage = "Holiday not found.";

            IsSuccess = false;

            return RedirectToPage();
        }


        // Update existing holiday

        holiday.Name = Input.Name;

        holiday.Date = Input.Date;

        holiday.ApplicableState =
            Input.ApplicableState;

        holiday.IsPaid =
            Input.IsPaid;

        holiday.IsRecurringYearly =
            Input.IsRecurringYearly;


        await _context.SaveChangesAsync();


        StatusMessage =
            $"Holiday '{holiday.Name}' updated successfully!";

        IsSuccess = true;


        return RedirectToPage(
            new
            {
                year = holiday.Date.Year,
                month = holiday.Date.Month
            });
    }


    // =========================================================
    // DELETE HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostDeleteAsync(
        Guid id,
        int? year,
        int? month)
    {
        var holiday =
            await _context.PublicHolidays
                .FindAsync(id);

        if (holiday != null)
        {
            _context.PublicHolidays.Remove(holiday);

            await _context.SaveChangesAsync();

            StatusMessage =
                "Holiday deleted successfully.";

            IsSuccess = true;
        }
        else
        {
            StatusMessage =
                "Holiday not found.";

            IsSuccess = false;
        }


        return RedirectToPage(
            new
            {
                year = year ?? DateTime.Today.Year,

                month = month ?? DateTime.Today.Month
            });
    }


    // =========================================================
    // LOAD HOLIDAYS
    // =========================================================

    private async Task LoadHolidays()
    {
        Holidays = await _context.PublicHolidays
            .OrderBy(h => h.Date)
            .ToListAsync();
    }
}