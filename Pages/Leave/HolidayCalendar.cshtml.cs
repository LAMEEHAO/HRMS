using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.HolidayCalendar;

[Authorize]
public class HolidayCalendarModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService? _navigation;
    private readonly WorkingCalendarService _calendarService;

    // navigation and calendarService are optional so existing callers that build the page
    // with three arguments keep working; DI supplies both at runtime.
    public HolidayCalendarModel(
        HrmsDbContext context,
        ICurrentCompanyContext companyContext,
        IHrmsAuditWriter audit,
        INavigationPermissionService? navigation = null,
        WorkingCalendarService? calendarService = null
    )
    {
        _context = context;
        _companyContext = companyContext;
        _audit = audit;
        _navigation = navigation;
        _calendarService = calendarService ?? new WorkingCalendarService(context);
    }

    // =========================================================
    // ACCESS RIGHTS (Access Right Setup > Holiday Calendar)
    // View only sees the holiday list and the company shifts. Create adds holidays and shifts, Edit
    // changes them, Delete removes them. The page hides what the user cannot do, and every handler
    // checks the same rights again on the server.
    // =========================================================

    public bool CanCreateHolidays { get; private set; }
    public bool CanEditHolidays { get; private set; }
    public bool CanDeleteHolidays { get; private set; }

    /// <summary>May use the shift form at all (to add, change or remove shifts).</summary>
    public bool CanChangeShifts => CanCreateHolidays || CanEditHolidays || CanDeleteHolidays;

    public override async Task OnPageHandlerExecutionAsync(
        PageHandlerExecutingContext handlerContext,
        PageHandlerExecutionDelegate next
    )
    {
        if (_navigation?.IsDatabaseDriven != true)
        {
            CanCreateHolidays =
                CanEditHolidays =
                CanDeleteHolidays =
                    User.Identity?.IsAuthenticated == true
                    && (User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN"));
        }
        else
        {
            var access = await _navigation.GetModuleAccessAsync(
                User,
                "holiday-calendar",
                HttpContext.RequestAborted
            );
            CanCreateHolidays = access != null && (access.IsSystemAccount || access.CanCreate);
            CanEditHolidays = access != null && (access.IsSystemAccount || access.CanEdit);
            CanDeleteHolidays = access != null && (access.IsSystemAccount || access.CanDelete);
        }

        await next();
    }

    // =========================================================
    // EMPLOYEE VIEW (highlights the days that follow the employee's shift)
    // =========================================================

    public sealed class EmployeeOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
    }

    /// <summary>Employees the signed-in user may pick in the calendar's "Working days for" list.</summary>
    public List<EmployeeOption> EmployeeOptions { get; private set; } = new();
    public List<BranchSite> BranchOptions { get; private set; } = new();

    /// <summary>False when the user's data scope for this page is SELF or TEAM.</summary>
    public bool CanPickEmployee { get; private set; } = true;

    /// <summary>The employee whose pattern is highlighted; null means the company default calendar.</summary>
    public long? SelectedEmployeeId { get; private set; }

    /// <summary>Value for the employeeId query string: 0 keeps "company default" selected.</summary>
    public long RouteEmployeeId => SelectedEmployeeId ?? 0;

    public string? SelectedEmployeeName { get; private set; }

    /// <summary>Weekly pattern used to highlight the calendar (shift, else company calendar).</summary>
    public WorkingCalendarService.WorkPattern ViewPattern { get; private set; } = new();

    /// <summary>Public holidays (for the viewed month) that are a day off under ViewPattern.</summary>
    public HashSet<DateTime> ViewHolidayDates { get; private set; } = new();

    public string PatternSourceText =>
        SelectedEmployeeName == null
            ? Loc.T("Company default calendar")
            : $"{SelectedEmployeeName} · {Loc.T(ViewPattern.Source)}";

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
        public bool IsRecurringYearly { get; set; } = false;
        public long? BranchId { get; set; }
    }

    // =========================================================
    // CALENDAR
    // =========================================================

    public int SelectedYear { get; set; }

    public int SelectedMonth { get; set; }

    public string MonthYear => new DateTime(SelectedYear, SelectedMonth, 1).ToString("MMMM yyyy", CultureInfo.CurrentUICulture);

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
        long? employeeId = null
    )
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

        BranchOptions = await _context
            .Set<BranchSite>()
            .AsNoTracking()
            .Where(b => b.CompanyId == activeCompanyId && b.IsActive && b.DeletedAt == null)
            .OrderBy(b => b.SiteName)
            .ToListAsync();

        if (!Companies.Any())
        {
            return;
        }

        SelectedCompanyId = activeCompanyId;

        await LoadCompanyCalendar();
        await LoadEmployeeViewAsync(employeeId, Companies[0].State);
    }

    // Check branch
    private async Task<bool> IsValidBranchAsync(long companyId, long? branchId)
    {
        if (!branchId.HasValue)
            return false;

        return await _context
            .Set<BranchSite>()
            .AsNoTracking()
            .AnyAsync(b =>
                b.Id == branchId.Value
                && b.CompanyId == companyId
                && b.IsActive
                && b.DeletedAt == null
            );
    }

    // =========================================================
    // EMPLOYEE VIEW
    // =========================================================

    private async Task LoadEmployeeViewAsync(long? requestedEmployeeId, string? companyState)
    {
        var access =
            _navigation == null
                ? null
                : await _navigation.GetModuleAccessAsync(User, "holiday-calendar");
        // Only people who manage the calendar (HR / admin / holiday-calendar create, edit or delete
        // rights) may look at other employees. DataScope defaults to COMPANY for every role, so it
        // cannot be the only test: a normal employee gets their own calendar and the company
        // default calendar, nothing else.
        var isCalendarManager =
            CanCreateHolidays
            || CanEditHolidays
            || CanDeleteHolidays
            || access?.IsSystemAccount == true
            || (_navigation?.IsDatabaseDriven != true && (User.IsInRole("HR_MANAGER") || User.IsInRole("SUPER_ADMIN")));
        var scopeAllowsOthers = access == null || access.DataScope is "COMPANY" or "ORGANIZATION";
        CanPickEmployee = isCalendarManager && scopeAllowsOthers;

        long? ownEmployeeId = null;
        if (long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            ownEmployeeId = await _context
                .Users.Where(u => u.Id == userId)
                .Select(u => u.EmployeeId)
                .FirstOrDefaultAsync();
        }

        var query = _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == SelectedCompanyId && e.DeletedAt == null && e.IsActive);
        if (!CanPickEmployee)
            query = ownEmployeeId.HasValue
                ? query.Where(e => e.Id == ownEmployeeId.Value)
                : query.Where(e => false);

        var rows = await query
            .OrderBy(e => e.FullName)
            .Select(e => new
            {
                e.Id,
                e.FullName,
                e.DepartmentId,
            })
            .ToListAsync();

        var departmentIds = rows.Select(e => e.DepartmentId).Distinct().ToList();
        var departmentNames = await _context
            .Departments.AsNoTracking()
            .Where(d => departmentIds.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.DepartmentName);

        EmployeeOptions = rows.Select(e => new EmployeeOption
            {
                Id = e.Id,
                Name = string.IsNullOrWhiteSpace(e.FullName) ? Loc.T("Employee #{0}", e.Id) : e.FullName!,
                Department = departmentNames.GetValueOrDefault(e.DepartmentId, string.Empty),
            })
            .ToList();

        // No employeeId in the URL: open on the signed-in user's own pattern when they have one.
        // employeeId=0 is the explicit "company default calendar" choice.
        var chosen = requestedEmployeeId switch
        {
            null => ownEmployeeId,
            0 => null,
            _ => requestedEmployeeId,
        };
        var selected = chosen.HasValue ? rows.FirstOrDefault(e => e.Id == chosen.Value) : null;

        WorkingCalendarService.WorkPattern? pattern = null;
        if (selected != null)
        {
            SelectedEmployeeId = selected.Id;
            SelectedEmployeeName = EmployeeOptions.First(x => x.Id == selected.Id).Name;
            pattern = await _calendarService.ResolveEmployeeShiftPatternAsync(
                SelectedCompanyId,
                selected.Id,
                selected.DepartmentId
            );
        }

        // No employee, or a department without a shift: use the company default calendar that
        // LoadCompanyCalendar already read (read-only, nothing is written).
        ViewPattern =
            pattern
            ?? new WorkingCalendarService.WorkPattern
            {
                CompanyId = SelectedCompanyId,
                Source = "Company working calendar",
                WorkingDays = WorkingDays.ToDictionary(w => w.DayOfWeek, w => w.IsWorkingDay),
                WorkingHours = WorkingDays.ToDictionary(w => w.DayOfWeek, w => w.WorkingHours),
                WorkingTimes = ShiftDays
                    .Where(d =>
                        d.Shifts.Count > 0
                        && WorkingDays.Any(w => w.DayOfWeek == d.Day && w.IsWorkingDay)
                    )
                    .ToDictionary(
                        d => d.Day,
                        d =>
                            string.Join(
                                ", ",
                                d.Shifts.OrderBy(s => s.Start, StringComparer.Ordinal)
                                    .Select(s => $"{s.Start}–{s.End}")
                            )
                    ),
                ObservePublicHolidays = true,
            };
        if (ViewPattern.ObservePublicHolidays)
        {
            var monthStart = new DateTime(SelectedYear, SelectedMonth, 1);
            ViewHolidayDates = await _calendarService.GetHolidayDatesAsync(
                SelectedCompanyId,
                companyState,
                monthStart,
                monthStart.AddMonths(1).AddDays(-1)
            );
        }
    }

    // =========================================================
    // ADD HOLIDAY
    // =========================================================

    public async Task<IActionResult> OnPostAddAsync(long companyId, int? year, int? month)
    {
        if (companyId != _companyContext.RequireCompanyId() || !CanCreateHolidays)
            return Forbid();

        if (!await IsValidBranchAsync(companyId, Input.BranchId))
        {
            StatusMessage = Loc.T("Please select an active branch belonging to your company.");
            IsSuccess = false;
            return RedirectToPage(
                new
                {
                    companyId,
                    year = Input.Date.Year,
                    month = Input.Date.Month,
                    tab = "settings",
                }
            );
        }

        var companyExists = await _context.Companies.AnyAsync(c =>
            c.Id == companyId && c.IsActive && c.DeletedAt == null
        );

        if (!companyExists)
        {
            StatusMessage = Loc.T("Company not found or inactive.");
            IsSuccess = false;
            return RedirectToPage(new { tab = "settings" });
        }

        var holiday = new PublicHoliday
        {
            CompanyId = companyId,
            BranchId = Input.BranchId,
            Name = Input.Name.Trim(),
            Date = Input.Date,
            IsRecurringYearly = Input.IsRecurringYearly,
            ApplicableState = "ALL",
        };

        _context.PublicHolidays.Add(holiday);

        _audit.RecordChanges(
            "PublicHoliday",
            AuditAction.Create,
            0,
            $"Added holiday '{holiday.Name}' on {holiday.Date:yyyy-MM-dd} for branch {holiday.BranchId}",
            "Holiday",
            HolidayChanges(null, holiday)
        );

        await _context.SaveChangesAsync();

        StatusMessage = Loc.T("Holiday '{0}' added successfully!", holiday.Name);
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
        if (companyId != _companyContext.RequireCompanyId() || !CanEditHolidays)
            return Forbid();

        var holiday = await _context.PublicHolidays.FirstOrDefaultAsync(h =>
            h.Id == id && h.CompanyId == companyId
        );

        if (holiday == null)
        {
            StatusMessage = Loc.T("Holiday not found.");
            IsSuccess = false;
            return RedirectToPage(new { companyId, tab = "settings" });
        }

        if (!await IsValidBranchAsync(companyId, Input.BranchId))
        {
            StatusMessage = Loc.T("Please select an active branch belonging to your company.");
            IsSuccess = false;
            return RedirectToPage(
                new
                {
                    companyId,
                    year = Input.Date.Year,
                    month = Input.Date.Month,
                    tab = "settings",
                }
            );
        }

        var before = new PublicHoliday
        {
            CompanyId = holiday.CompanyId,
            BranchId = holiday.BranchId,
            Name = holiday.Name,
            Date = holiday.Date,
            ApplicableState = holiday.ApplicableState,
            IsRecurringYearly = holiday.IsRecurringYearly,
        };

        holiday.Name = Input.Name.Trim();
        holiday.Date = Input.Date;
        holiday.BranchId = Input.BranchId;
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

        StatusMessage = Loc.T("Holiday '{0}' updated successfully!", holiday.Name);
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
        if (companyId != _companyContext.RequireCompanyId() || !CanDeleteHolidays)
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

            StatusMessage = Loc.T("Holiday deleted successfully.");
            IsSuccess = true;
        }
        else
        {
            StatusMessage = Loc.T("Holiday not found.");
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
            .PublicHolidays.AsNoTracking()
            .Include(h => h.Branch)
            .Where(h => h.CompanyId == SelectedCompanyId)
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

        var storedShifts = await _context
            .CompanyShifts.AsNoTracking()
            .Where(s => s.CompanyId == SelectedCompanyId && s.BranchId == null)
            .OrderBy(s => s.DayOfWeek)
            .ThenBy(s => s.SortOrder)
            .ThenBy(s => s.Id)
            .ToListAsync();

        ShiftDays = WorkingDays
            .Select(workingDay =>
            {
                var rows = storedShifts
                    .Where(s => s.DayOfWeek == workingDay.DayOfWeek)
                    .Select(s => new ShiftRow
                    {
                        Name = s.Name,
                        Start = s.StartTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                        End = s.EndTime.ToString("HH:mm", CultureInfo.InvariantCulture),
                        BreakMinutes = s.BreakMinutes,
                    })
                    .ToList();

                // Existing calendars were saved as "working day + hours" before shifts existed.
                // Show that as one editable shift so saving does not silently remove the day.
                if (rows.Count == 0 && workingDay.IsWorkingDay)
                {
                    var hours = workingDay.WorkingHours > 0 ? workingDay.WorkingHours : 8m;
                    hours = Math.Min(hours, 23.5m);
                    var start = new TimeOnly(9, 0);
                    rows.Add(
                        new ShiftRow
                        {
                            Name = "Regular shift",
                            Start = start.ToString("HH:mm", CultureInfo.InvariantCulture),
                            End = start
                                .AddMinutes((double)(hours * 60m))
                                .ToString("HH:mm", CultureInfo.InvariantCulture),
                            BreakMinutes = 0,
                        }
                    );
                }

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
        if (companyId != _companyContext.RequireCompanyId() || !CanChangeShifts)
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
            return Back(Loc.T("The shift form was incomplete. Please try again."), false);

        var week = Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => new List<ShiftInput>());

        for (var i = 0; i < count; i++)
        {
            if (shiftDay[i] < 0 || shiftDay[i] > 6)
                return Back(Loc.T("A shift referred to an invalid weekday."), false);

            if (
                !TimeOnly.TryParse(shiftStart[i], CultureInfo.InvariantCulture, out var start)
                || !TimeOnly.TryParse(shiftEnd[i], CultureInfo.InvariantCulture, out var end)
            )
                return Back(Loc.T("Shift '{0}' needs a valid start and end time.", shiftName[i]), false);

            week[(DayOfWeek)shiftDay[i]]
                .Add(
                    new ShiftInput((shiftName[i] ?? string.Empty).Trim(), start, end, shiftBreak[i])
                );
        }

        foreach (var (day, shifts) in week)
        {
            var error = WorkingShiftService.Validate(shifts, out var hours);
            if (error == null && hours > 24m)
                error = Loc.T("A day cannot have more than 24 paid hours of shifts.");
            if (error != null)
                return Back($"{Loc.T(day.ToString())}: {error}", false);
        }

        // Describe the "before" state for the audit trail.
        SelectedCompanyId = companyId;
        await LoadCompanyCalendar();

        // What the save does decides which right it needs. Per day, a posted shift that matches a
        // stored one is unchanged; a stored shift that is gone and a new one in its place is a change
        // (Edit); shifts only added are Create; shifts only removed are Delete.
        static string ShiftKey(string? name, string start, string end, int breakMinutes) =>
            $"{(name ?? "").Trim()}|{start}|{end}|{breakMinutes}";
        var modified = 0;
        var added = 0;
        var removed = 0;
        foreach (var (day, posted) in week)
        {
            var left = (ShiftDays.FirstOrDefault(d => d.Day == day)?.Shifts ?? new())
                .Select(s => ShiftKey(s.Name, s.Start, s.End, s.BreakMinutes))
                .ToList();
            var extra = new List<string>();
            foreach (var shift in posted)
            {
                var key = ShiftKey(
                    shift.Name,
                    shift.Start.ToString("HH:mm", CultureInfo.InvariantCulture),
                    shift.End.ToString("HH:mm", CultureInfo.InvariantCulture),
                    shift.BreakMinutes
                );
                if (!left.Remove(key))
                    extra.Add(key);
            }
            var paired = Math.Min(left.Count, extra.Count);
            modified += paired;
            added += extra.Count - paired;
            removed += left.Count - paired;
        }
        if (
            (modified > 0 && !CanEditHolidays)
            || (added > 0 && !CanCreateHolidays)
            || (removed > 0 && !CanDeleteHolidays)
        )
            return Back(
                Loc.T("You do not have permission to make this kind of change to the company shifts."),
                false
            );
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

        return Back(Loc.T("Company working shifts updated successfully."), true);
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
        Add("Branch ID", before?.BranchId, after?.BranchId);
        Add("Recurring yearly", before?.IsRecurringYearly, after?.IsRecurringYearly);

        return changes;
    }
}
