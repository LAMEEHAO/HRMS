using System.Globalization;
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
    private readonly IHrmsAuditWriter _audit;

    public HolidayCalendarModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        IHrmsAuditWriter audit
    )
    {
        _context = context;
        _companyContext = companyContext;
        _audit = audit;
    }

    // =========================================================
    // DATA
    // =========================================================

    public List<PublicHoliday> Holidays { get; set; } = new();

    public List<Company> Companies { get; set; } = new();

    public long SelectedCompanyId { get; set; }

    // One row per weekday (company default calendar). IsWorkingDay is derived from the shifts.
    public List<CompanyWorkingDay> WorkingDays { get; set; } = new();

    // Shifts per weekday for the company default calendar, Monday first.
    public List<DayShifts> ShiftDays { get; set; } = new();

    public sealed class EmployeeOption
    {
        public long Id { get; set; }
        public string FullName { get; set; } = string.Empty;
    }

    public List<EmployeeOption> Employees { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public long? SelectedEmployeeId { get; set; }

    // Dates on which the selected employee has a working shift.
    public HashSet<DateTime> EmployeeWorkingDates { get; set; } = new();

    // Shift names and hours to display on the calendar.
    public Dictionary<DateTime, string> EmployeeShiftLabels { get; set; } = new();

    public sealed class ShiftRow
    {
        public string Name { get; set; } = string.Empty;
        public string Start { get; set; } = "09:00";
        public string End { get; set; } = "17:00";
        public int BreakMinutes { get; set; }
    }

    public sealed class DayShifts
    {
        public DayOfWeek Day { get; set; }
        public List<ShiftRow> Shifts { get; set; } = new();
    }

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
    public async Task OnGetAsync(
        int? year,
        int? month,
        long? companyId,
        string? tab,
        long? employeeId
    )
    {
        ActiveTab = string.Equals(tab, "settings", StringComparison.OrdinalIgnoreCase)
            ? "settings"
            : "calendar";

        SelectedYear = year ?? DateTime.Today.Year;
        SelectedMonth = month ?? DateTime.Today.Month;

        if (SelectedMonth < 1 || SelectedMonth > 12)
            SelectedMonth = DateTime.Today.Month;

        long activeCompanyId = _companyContext.RequireCompanyId();

        Companies = await _context
            .Companies.AsNoTracking()
            .Where(c => c.Id == activeCompanyId && c.IsActive && c.DeletedAt == null)
            .OrderBy(c => c.CompanyName)
            .ToListAsync();

        if (!Companies.Any())
            return;

        SelectedCompanyId = activeCompanyId;

        Employees = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == activeCompanyId && e.DeletedAt == null)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeOption { Id = e.Id, FullName = e.FullName })
            .ToListAsync();

        // Only accept an employee belonging to the current company.
        SelectedEmployeeId =
            employeeId.HasValue && Employees.Any(e => e.Id == employeeId.Value)
                ? employeeId.Value
                : null;

        await LoadCompanyCalendar();

        if (SelectedEmployeeId.HasValue)
            await LoadEmployeeScheduleAsync(activeCompanyId, SelectedEmployeeId.Value);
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

        _audit.RecordChanges(
            "PublicHoliday",
            AuditAction.Create,
            0,
            $"Added holiday '{holiday.Name}' on {holiday.Date:yyyy-MM-dd}",
            "Holiday",
            HolidayChanges(null, holiday)
        );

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

        var before = new PublicHoliday
        {
            Name = holiday.Name,
            Date = holiday.Date,
            ApplicableState = holiday.ApplicableState,
            IsPaid = holiday.IsPaid,
            IsRecurringYearly = holiday.IsRecurringYearly,
        };

        holiday.Name = Input.Name;
        holiday.Date = Input.Date;
        holiday.ApplicableState = Input.ApplicableState;
        holiday.IsPaid = Input.IsPaid;
        holiday.IsRecurringYearly = Input.IsRecurringYearly;

        _audit.RecordChanges(
            "PublicHoliday",
            AuditAction.Update,
            0,
            $"Updated holiday '{holiday.Name}'",
            "Holiday",
            HolidayChanges(before, holiday)
        );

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

            _audit.RecordChanges(
                "PublicHoliday",
                AuditAction.Delete,
                0,
                $"Deleted holiday '{holiday.Name}' ({holiday.Date:yyyy-MM-dd})",
                "Holiday",
                HolidayChanges(holiday, null)
            );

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

    private async Task LoadEmployeeScheduleAsync(long companyId, long employeeId)
    {
        EmployeeWorkingDates.Clear();
        EmployeeShiftLabels.Clear();

        var shiftService = new ShiftScheduleService(_context);

        var firstDate = new DateOnly(SelectedYear, SelectedMonth, 1);

        int daysInMonth = DateTime.DaysInMonth(SelectedYear, SelectedMonth);

        for (int day = 0; day < daysInMonth; day++)
        {
            var workDate = firstDate.AddDays(day);

            var resolved = await shiftService.ResolveForEmployeeAsync(
                companyId,
                employeeId,
                workDate,
                HttpContext.RequestAborted
            );

            if (!resolved.IsWorkingDay)
                continue;

            var dateKey = workDate.ToDateTime(TimeOnly.MinValue);

            EmployeeWorkingDates.Add(dateKey);

            var shiftDescriptions = resolved.Shifts.Select(s =>
                $"{s.Name} "
                + $"{s.StartTime?.ToString("HH:mm") ?? "--:--"}-"
                + $"{s.EndTime?.ToString("HH:mm") ?? "--:--"}"
            );

            EmployeeShiftLabels[dateKey] = string.Join(", ", shiftDescriptions);
        }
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

        // Company default calendar only. Branch specific rows (BranchId != null) share
        // the same table, so without this filter every weekday was listed more than once.
        var storedDays = await _context
            .CompanyWorkingDays.AsNoTracking()
            .Where(w => w.CompanyId == SelectedCompanyId && w.BranchId == null)
            .OrderBy(w => w.Id)
            .ToListAsync();

        WorkingDays = storedDays.GroupBy(w => w.DayOfWeek).Select(g => g.First()).ToList();

        // Ensure all seven days exist
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            if (WorkingDays.Any(w => w.DayOfWeek == day))
            {
                continue;
            }

            bool isWeekday = day != DayOfWeek.Saturday && day != DayOfWeek.Sunday;

            WorkingDays.Add(
                new CompanyWorkingDay
                {
                    // Stable keys for unsaved defaults; never inserted with this ID.
                    Id = -((long)day + 1),
                    CompanyId = SelectedCompanyId,
                    DayOfWeek = day,
                    IsWorkingDay = isWeekday,
                    WorkingHours = isWeekday ? 8m : 0m,
                }
            );
        }

        // Monday → Sunday
        WorkingDays = WorkingDays.OrderBy(w => ((int)w.DayOfWeek + 6) % 7).ToList();

        var storedShifts = await new WorkingShiftService(_context).ListAsync(
            SelectedCompanyId,
            null
        );

        ShiftDays = WorkingDays
            .Select(workingDay =>
            {
                var rows = storedShifts
                    .Where(s => s.DayOfWeek == workingDay.DayOfWeek)
                    .OrderBy(s => s.SortOrder)
                    .Select(s => new ShiftRow
                    {
                        Name = s.Name,
                        Start = s.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                        End = s.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                        BreakMinutes = s.BreakMinutes,
                    })
                    .ToList();

                // ...keep the existing legacy "Regular shift" fallback block unchanged...

                return new DayShifts { Day = workingDay.DayOfWeek, Shifts = rows };
            })
            .ToList();
    }

    // =========================================================
    // SAVE COMPANY SHIFTS
    // A weekday with at least one shift is a working day; a weekday with none is not.
    // The form posts parallel lists (one entry per shift row), so rows can be
    // added, edited and removed freely on the client.
    // =========================================================

    public async Task<IActionResult> OnPostSaveShiftsAsync(
        long companyId,
        int year,
        int month,
        List<int>? shiftDay,
        List<string>? shiftName,
        List<string>? shiftStart,
        List<string>? shiftEnd,
        List<int>? shiftBreak
    )
    {
        if (companyId != _companyContext.RequireCompanyId())
            return Forbid();

        shiftDay ??= new();
        shiftName ??= new();
        shiftStart ??= new();
        shiftEnd ??= new();
        shiftBreak ??= new();

        IActionResult Back(string message, bool success)
        {
            StatusMessage = message;
            IsSuccess = success;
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

        var count = shiftDay.Count;
        if (
            shiftName.Count != count
            || shiftStart.Count != count
            || shiftEnd.Count != count
            || shiftBreak.Count != count
        )
            return Back("The shift form was incomplete. Please try again.", false);

        var week = Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => new List<ShiftInput>());

        for (var i = 0; i < count; i++)
        {
            if (shiftDay[i] < 0 || shiftDay[i] > 6)
                return Back("A shift referred to an invalid weekday.", false);

            if (
                !TimeOnly.TryParse(shiftStart[i], CultureInfo.InvariantCulture, out var start)
                || !TimeOnly.TryParse(shiftEnd[i], CultureInfo.InvariantCulture, out var end)
            )
                return Back($"Shift '{shiftName[i]}' needs a valid start and end time.", false);

            week[(DayOfWeek)shiftDay[i]]
                .Add(
                    new ShiftInput((shiftName[i] ?? string.Empty).Trim(), start, end, shiftBreak[i])
                );
        }

        foreach (var (day, shifts) in week)
        {
            var error = WorkingShiftService.Validate(shifts, out var hours);
            if (error == null && hours > 24m)
                error = "A day cannot have more than 24 paid hours of shifts.";
            if (error != null)
                return Back($"{day}: {error}", false);
        }

        // Describe the "before" state for the audit trail.
        SelectedCompanyId = companyId;
        await LoadCompanyCalendar();
        var before = ShiftDays.ToDictionary(d => d.Day, d => Describe(d.Shifts));
        var after = week.ToDictionary(
            d => d.Key,
            d =>
                Describe(
                    d.Value.Select(x => new ShiftRow
                    {
                        Name = x.Name,
                        Start = x.Start.ToString("HH:mm", CultureInfo.InvariantCulture),
                        End = x.End.ToString("HH:mm", CultureInfo.InvariantCulture),
                        BreakMinutes = x.BreakMinutes,
                    })
                )
        );

        var changes = Enum.GetValues<DayOfWeek>()
            .OrderBy(d => ((int)d + 6) % 7)
            .Where(d => before[d] != after[d])
            .Select(d => new AuditChange
            {
                Field = d.ToString(),
                OldValue = before[d],
                NewValue = after[d],
            })
            .ToList();

        // Stored rows may still differ from what the page showed (e.g. a legacy
        // "working day + hours" day), so always save, but only audit real changes.
        await new WorkingShiftService(_context).SaveWeekAsync(
            companyId,
            null,
            week.ToDictionary(d => d.Key, d => (IReadOnlyList<ShiftInput>)d.Value),
            HttpContext.RequestAborted
        );

        if (changes.Count > 0)
        {
            _audit.RecordChanges(
                "WorkingShift",
                AuditAction.Update,
                companyId,
                $"Updated company working shifts ({changes.Count} day(s) changed)",
                "Working Shifts",
                changes
            );
            await _context.SaveChangesAsync();
        }

        return Back("Company working shifts updated successfully.", true);
    }

    // =========================================================
    // AUDIT HELPERS
    // =========================================================

    private static string Describe(IEnumerable<ShiftRow> shifts)
    {
        var list = shifts.OrderBy(s => s.Start, StringComparer.Ordinal).ToList();
        if (list.Count == 0)
            return "Non-working day";

        return string.Join(
            "; ",
            list.Select(s =>
                $"{s.Name} {s.Start}-{s.End}"
                + (s.BreakMinutes > 0 ? $" (break {s.BreakMinutes} min)" : "")
            )
        );
    }

    private static List<AuditChange> HolidayChanges(PublicHoliday? before, PublicHoliday? after)
    {
        var changes = new List<AuditChange>();

        void Add(string field, object? oldValue, object? newValue)
        {
            if (before != null && after != null && Equals(oldValue, newValue))
                return;
            changes.Add(
                new AuditChange
                {
                    Field = field,
                    OldValue = oldValue,
                    NewValue = newValue,
                }
            );
        }

        Add("Name", before?.Name, after?.Name);
        Add("Date", before?.Date.ToString("yyyy-MM-dd"), after?.Date.ToString("yyyy-MM-dd"));
        Add("Applicable state", before?.ApplicableState, after?.ApplicableState);
        Add("Paid", before?.IsPaid, after?.IsPaid);
        Add("Recurring yearly", before?.IsRecurringYearly, after?.IsRecurringYearly);

        return changes;
    }
}
