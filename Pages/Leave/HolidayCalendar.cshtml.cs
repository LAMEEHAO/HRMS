using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Data;
using HrmsLogin.Models;

namespace HrmsLogin.Pages.HrPayroll.Holiday;

public class HolidaysModel : PageModel
{
    private readonly HrmsDbContext _context;

    public HolidaysModel(HrmsDbContext context)
    {
        _context = context;
    }

    public List<PublicHoliday> Holidays { get; set; } = new();

    [BindProperty]
    public HolidayInputModel Input { get; set; } = new();

    public int SelectedYear { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public bool IsSuccess { get; set; } = true;

    public class HolidayInputModel
    {
        public string Name { get; set; } = string.Empty;
        public DateTime Date { get; set; } = DateTime.Today;
        public string ApplicableState { get; set; } = "ALL";
        public bool IsPaid { get; set; } = true;
        public bool IsRecurringYearly { get; set; } = false;
    }

    public async Task OnGetAsync(int? year)
    {
        SelectedYear = year ?? DateTime.Now.Year;

        Holidays = await _context.PublicHolidays
            .Where(h => h.Date.Year == SelectedYear || h.IsRecurringYearly)
            .OrderBy(h => h.Date)
            .ToListAsync();
    }

    public async Task<IActionResult> OnPostAddAsync(int? year)
    {
        SelectedYear = year ?? DateTime.Now.Year;

        if (!ModelState.IsValid)
        {
            StatusMessage = "Invalid holiday input data.";
            IsSuccess = false;
            return RedirectToPage(new { year = SelectedYear });
        }

        var defaultCompany = await _context.Companies.FirstOrDefaultAsync();
        if (defaultCompany == null)
        {
            StatusMessage = "No company configured in system.";
            IsSuccess = false;
            return RedirectToPage(new { year = SelectedYear });
        }

        var holiday = new PublicHoliday
        {
            CompanyId = defaultCompany.Id,
            Name = Input.Name,
            Date = Input.Date,
            ApplicableState = Input.ApplicableState,
            IsPaid = Input.IsPaid,
            IsRecurringYearly = Input.IsRecurringYearly
        };

        _context.PublicHolidays.Add(holiday);
        await _context.SaveChangesAsync();

        StatusMessage = $"Holiday '{holiday.Name}' added successfully!";
        IsSuccess = true;

        return RedirectToPage(new { year = holiday.Date.Year });
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id, int? year)
    {
        SelectedYear = year ?? DateTime.Now.Year;

        var holiday = await _context.PublicHolidays.FindAsync(id);
        if (holiday != null)
        {
            _context.PublicHolidays.Remove(holiday);
            await _context.SaveChangesAsync();
            StatusMessage = "Holiday deleted successfully.";
            IsSuccess = true;
        }
        else
        {
            StatusMessage = "Holiday not found.";
            IsSuccess = false;
        }

        return RedirectToPage(new { year = SelectedYear });
    }
}