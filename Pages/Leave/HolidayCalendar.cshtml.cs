using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.HolidayCalendar;

[Authorize]
public class HolidayCalendarModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly WorkingShiftService _shifts;

    public HolidayCalendarModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        WorkingShiftService shifts
    )
    {
        _context = context;
        _companyContext = companyContext;
        _shifts = shifts;
    }

    // =========================================================
    // DATA
    // =========================================================
    public long SelectedCompanyId { get; set; }
    public List<PublicHoliday> Holidays { get; set; } = new();
    public List<Company> Companies { get; set; } = new();
    public List<CompanyWorkingDay> WorkingDays { get; set; } = new();

    // =========================================================
    // TAB NAVIGATION
    // =========================================================

    public string ActiveTab { get; private set; } = "calendar";
    public bool IsCalendarTab =>
        string.Equals(ActiveTab, "calendar", StringComparison.OrdinalIgnoreCase);
    public bool IsSettingsTab =>
        string.Equals(ActiveTab, "settings", StringComparison.OrdinalIgnoreCase);

    // =========================================================
    // HOLIDAY INPUT
    // =========================================================

    [BindProperty]
    public HolidayInputModel Input { get; set; } = new();

    public class HolidayInputModel
    {
        public string Name { get; set; } = string.Empty;

        public DateTime Date { get; set; } = DateTime.Today;

        public string ApplicableState { get; set; } = "ALL";

        public bool IsPaid { get; set; } = true;

        public bool IsRecurringYearly { get; set; } = false;
    }

    // =========================================================
    // CALENDAR
    // =========================================================

    public int SelectedYear { get; set; }

    public int SelectedMonth { get; set; }

    public string MonthYear => new DateTime(SelectedYear, SelectedMonth, 1).ToString("MMMM yyyy");

    // =========================================================
    // BRANCH SITE
    // =========================================================

    [BindProperty(SupportsGet = true)]
    public long? BranchId { get; set; }
    public List<BranchSite> Branches { get; set; } = new();
    public List<CompanyShift> Shifts { get; set; } = new();
    public bool UsingCompanyDefault { get; set; }

    public sealed class ShiftRow
    {
        public int Day { get; set; }
        public string Name { get; set; } = "";
        public TimeOnly Start { get; set; }
        public TimeOnly End { get; set; }
        public int BreakMinutes { get; set; }
    }

    [BindProperty]
    public List<ShiftRow> ShiftRows { get; set; } = new();

    // =========================================================
    // STATUS
    // =========================================================

    [TempData]
    public string? StatusMessage { get; set; }

    [TempData]
    public bool IsSuccess { get; set; } = true;

    // =========================================================
    // GET
    // =========================================================

    public async Task OnGetAsync(int? year, int? month, long? companyId, string? tab)
    {
        ActiveTab = string.Equals(tab, "settings", StringComparison.OrdinalIgnoreCase)
            ? "settings"
            : "calendar";

        SelectedYear = year ?? DateTime.Today.Year;

        SelectedMonth = month ?? DateTime.Today.Month;

        if (SelectedMonth < 1 || SelectedMonth > 12)
        {
            SelectedMonth = DateTime.Today.Month;
        }

        var activeCompanyId = _companyContext.RequireCompanyId();
        Companies = await _context
            .Companies.Where(c => c.Id == activeCompanyId && c.IsActive && c.DeletedAt == null)
            .OrderBy(c => c.CompanyName)
            .ToListAsync();

        if (!Companies.Any())
        {
            return;
        }

        SelectedCompanyId = activeCompanyId;

        await LoadCompanyCalendar();
    }

    // =========================================================
    // ADD HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostAddAsync(long companyId, int? year, int? month)
    {
        if (companyId != _companyContext.RequireCompanyId())
            return Forbid();
        SelectedYear = Input.Date.Year;
        SelectedMonth = Input.Date.Month;

        var company = await _context.Companies.FirstOrDefaultAsync(c => c.Id == companyId);

        if (company == null)
        {
            StatusMessage = "Company not found.";
            IsSuccess = false;

            return RedirectToPage(new { companyId, tab = "settings" });
        }

        var holiday = new PublicHoliday
        {
            CompanyId = companyId,
            Name = Input.Name,
            Date = Input.Date,
            ApplicableState = Input.ApplicableState,
            IsPaid = Input.IsPaid,
            IsRecurringYearly = Input.IsRecurringYearly,
        };

        _context.PublicHolidays.Add(holiday);

        await _context.SaveChangesAsync();

        StatusMessage = $"Holiday '{holiday.Name}' added successfully!";

        IsSuccess = true;

        return RedirectToPage(
            new
            {
                companyId,
                year = holiday.Date.Year,
                month = holiday.Date.Month,
                tab = "settings",
            }
        );
    }

    // =========================================================
    // EDIT HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostEditAsync(Guid id, long companyId)
    {
        if (companyId != _companyContext.RequireCompanyId())
            return Forbid();
        var holiday = await _context.PublicHolidays.FirstOrDefaultAsync(h =>
            h.Id == id && h.CompanyId == companyId
        );

        if (holiday == null)
        {
            StatusMessage = "Holiday not found.";
            IsSuccess = false;

            return RedirectToPage(new { companyId, tab = "settings" });
        }

        holiday.Name = Input.Name;
        holiday.Date = Input.Date;
        holiday.ApplicableState = Input.ApplicableState;
        holiday.IsPaid = Input.IsPaid;
        holiday.IsRecurringYearly = Input.IsRecurringYearly;

        await _context.SaveChangesAsync();

        StatusMessage = $"Holiday '{holiday.Name}' updated successfully!";

        IsSuccess = true;

        return RedirectToPage(
            new
            {
                companyId,
                year = holiday.Date.Year,
                month = holiday.Date.Month,
                tab = "settings",
            }
        );
    }

    // =========================================================
    // DELETE HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostDeleteAsync(
        Guid id,
        long companyId,
        int? year,
        int? month
    )
    {
        if (companyId != _companyContext.RequireCompanyId())
            return Forbid();
        var holiday = await _context.PublicHolidays.FirstOrDefaultAsync(h =>
            h.Id == id && h.CompanyId == companyId
        );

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

        return RedirectToPage(
            new
            {
                companyId,
                year = year ?? DateTime.Today.Year,
                month = month ?? DateTime.Today.Month,
                tab = "settings",
            }
        );
    }

    // =========================================================
    // LOAD COMPANY CALENDAR
    // =========================================================

    private async Task LoadCompanyCalendar()
    {
        Branches = await _context
            .BranchSites.AsNoTracking()
            .Where(b => b.CompanyId == SelectedCompanyId && b.IsActive && b.DeletedAt == null)
            .OrderBy(b => b.SiteName)
            .ToListAsync();
        Shifts = await _shifts.ListAsync(SelectedCompanyId, BranchId);

        Holidays = await _context
            .PublicHolidays.Where(h => h.CompanyId == SelectedCompanyId)
            .OrderBy(h => h.Date)
            .ToListAsync();

        WorkingDays = await _context
            .CompanyWorkingDays.Where(w =>
                w.CompanyId == SelectedCompanyId && w.BranchId == BranchId
            )
            .ToListAsync();

        // -----------------------------------------------------
        // Ensure all seven days exist
        // -----------------------------------------------------

        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            if (WorkingDays.Any(w => w.DayOfWeek == day))
            {
                continue;
            }

            bool isWeekday = day != DayOfWeek.Saturday && day != DayOfWeek.Sunday;

            var defaultWorkingDay = new CompanyWorkingDay
            {
                // Stable form keys for unsaved defaults; never inserted with this ID.
                Id = -((long)day + 1),
                CompanyId = SelectedCompanyId,
                DayOfWeek = day,
                IsWorkingDay = isWeekday,
                WorkingHours = isWeekday ? 8m : 0m,
            };

            WorkingDays.Add(defaultWorkingDay);
        }

        // Monday → Sunday
        WorkingDays = WorkingDays.OrderBy(w => ((int)w.DayOfWeek + 6) % 7).ToList();
    }

    // =========================================================
    // SAVE COMPANY WORKING DAYS
    // =========================================================

    public async Task<IActionResult> OnPostSaveShiftsAsync(
        long companyId,
        long? branchId,
        int year,
        int month
    )
    {
        if (companyId != _companyContext.RequireCompanyId())
            return Forbid();
        if (
            branchId.HasValue
            && !await _context.BranchSites.AnyAsync(b =>
                b.Id == branchId && b.CompanyId == companyId && b.DeletedAt == null
            )
        )
            return NotFound();
        var week = new Dictionary<DayOfWeek, IReadOnlyList<ShiftInput>>();
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var list = ShiftRows
                .Where(r => r.Day == (int)day)
                .Select(r => new ShiftInput(r.Name ?? "", r.Start, r.End, r.BreakMinutes))
                .ToList();
            var error = WorkingShiftService.Validate(list, out _);
            if (error != null)
            {
                StatusMessage = $"{day}: {error}";
                IsSuccess = false;
                return RedirectToPage(
                    new
                    {
                        companyId,
                        year,
                        month,
                        tab = "settings",
                        branchId,
                    }
                );
            }
            week[day] = list;
        }
        await _shifts.SaveWeekAsync(companyId, branchId, week);
        StatusMessage = "Shifts saved.";
        IsSuccess = true;
        return RedirectToPage(
            new
            {
                companyId,
                year,
                month,
                tab = "settings",
                branchId,
            }
        );
    }
}
