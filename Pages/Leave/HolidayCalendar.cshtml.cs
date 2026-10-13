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

    public HolidayCalendarModel(HrmsDbContext context, ICurrentCompanyContext companyContext)
    {
        _context = context;
        _companyContext = companyContext;
    }

    // =========================================================
    // DATA
    // =========================================================

    public List<PublicHoliday> Holidays { get; set; } = new();

    public List<Company> Companies { get; set; } = new();

    public long SelectedCompanyId { get; set; }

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
        Companies = await _context.Companies.Where(c => c.Id == activeCompanyId && c.IsActive && c.DeletedAt == null).OrderBy(c => c.CompanyName).ToListAsync();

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
        if (companyId != _companyContext.RequireCompanyId()) return Forbid();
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
        if (companyId != _companyContext.RequireCompanyId()) return Forbid();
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
        if (companyId != _companyContext.RequireCompanyId()) return Forbid();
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
        Holidays = await _context
            .PublicHolidays.Where(h => h.CompanyId == SelectedCompanyId)
            .OrderBy(h => h.Date)
            .ToListAsync();

        WorkingDays = await _context
            .CompanyWorkingDays.Where(w => w.CompanyId == SelectedCompanyId)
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

    public async Task<IActionResult> OnPostSaveWorkingDaysAsync(
        long companyId,
        int year,
        int month,
        List<long>? WorkingDayIds
    )
    {
        if (companyId != _companyContext.RequireCompanyId()) return Forbid();
        WorkingDayIds ??= new List<long>();

        return await _context.Database.CreateExecutionStrategy().ExecuteAsync<IActionResult>(async () =>
        {
            _context.ChangeTracker.Clear();
            await using var transaction = await _context.Database.BeginTransactionAsync();

            // -----------------------------------------------------
            // Validate company
            // -----------------------------------------------------

            var companyExists = await _context.Companies.AnyAsync(c => c.Id == companyId);

            if (!companyExists)
            {
                StatusMessage = "Company not found.";
                IsSuccess = false;

                return RedirectToPage(
                    new
                    {
                        companyId,
                        year,
                        month,
                        tab = "settings",
                    }
                );
            }

            // -----------------------------------------------------
            // Load working-day records
            // -----------------------------------------------------

            var workingDays = await _context
                .CompanyWorkingDays.Where(w => w.CompanyId == companyId)
                .ToListAsync();

            bool recordsAdded = false;

            // -----------------------------------------------------
            // Ensure all seven days exist
            // -----------------------------------------------------

            foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            {
                if (workingDays.Any(w => w.DayOfWeek == day))
                {
                    continue;
                }

                bool isWeekday = day != DayOfWeek.Saturday && day != DayOfWeek.Sunday;

                var newWorkingDay = new CompanyWorkingDay
                {
                    CompanyId = companyId,
                    DayOfWeek = day,
                    IsWorkingDay = isWeekday,
                    WorkingHours = isWeekday ? 8m : 0m,
                };

                _context.CompanyWorkingDays.Add(newWorkingDay);

                workingDays.Add(newWorkingDay);

                recordsAdded = true;
            }

            var submittedIds = workingDays.ToDictionary(w => w.DayOfWeek,
                w => w.Id > 0 ? w.Id : -((long)w.DayOfWeek + 1));

            // Save new records first so generated IDs exist, retaining original form keys.
            if (recordsAdded)
            {
                await _context.SaveChangesAsync();
            }

            // -----------------------------------------------------
            // Apply submitted configuration
            // -----------------------------------------------------

            foreach (var workingDay in workingDays)
            {
                workingDay.IsWorkingDay = WorkingDayIds.Contains(submittedIds[workingDay.DayOfWeek]);

                var hoursKey = $"WorkingHours_{submittedIds[workingDay.DayOfWeek]}";

                if (workingDay.IsWorkingDay)
                {
                    if (Request.Form.TryGetValue(hoursKey, out var hoursValue))
                    {
                        if (decimal.TryParse(hoursValue, out var hours))
                        {
                            workingDay.WorkingHours = Math.Clamp(hours, 0m, 24m);
                        }
                    }
                }
                else
                {
                    workingDay.WorkingHours = 0m;
                }
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            StatusMessage = "Company working days updated successfully.";

            IsSuccess = true;

            return RedirectToPage(
                new
                {
                    companyId,
                    year,
                    month,
                    tab = "settings",
                }
            );
        });
    }
}
