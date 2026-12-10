using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

/// <summary>
/// Shift setup. A shift says which weekdays are working days (with a start and end time, from
/// which the working hours are calculated) and which are rest days, whether public holidays are
/// observed, and how many days of salary are deducted for a rest day / holiday that falls inside
/// an unpaid leave. A shift is assigned by department, to one specific employee, or to nobody
/// ("None": a general shift that can be given to individual employees from the Employee List).
/// Most specific wins: employee shift, then department shift, then the company calendar.
/// </summary>
[Authorize]
public partial class ShiftSetupModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _currentCompanyContext;
    private readonly IHrmsAuditWriter _audit;
    private readonly INavigationPermissionService? _navigation;

    public ShiftSetupModel(
        HrmsDbContext context,
        ICurrentCompanyContext currentCompanyContext,
        IHrmsAuditWriter audit,
        INavigationPermissionService? navigation = null
    )
    {
        _context = context;
        _currentCompanyContext = currentCompanyContext;
        _audit = audit;
        _navigation = navigation;
    }

    public string CurrentCompanyName { get; set; } = string.Empty;
    public List<ShiftRow> Shifts { get; set; } = new();
    public List<DepartmentOption> Departments { get; set; } = new();
    public List<BranchOption> Branches { get; set; } = new();
    public List<EmployeeOption> Employees { get; set; } = new();

    [TempData]
    public string Message { get; set; } = string.Empty;

    [TempData]
    public bool IsSuccess { get; set; }

    [BindProperty]
    public ShiftInputModel Input { get; set; } = new();

    // Monday first, as in the calendar page.
    public static readonly DayOfWeek[] WeekOrder =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday,
    ];

    private long GetCompanyId() => _currentCompanyContext.RequireCompanyId();

    public async Task OnGetAsync()
    {
        await LoadAsync();
        if (IsHolidayTab)
            await LoadHolidaysAsync();
    }

    private async Task LoadAsync()
    {
        var companyId = GetCompanyId();

        CurrentCompanyName =
            await _context
                .Companies.Where(c => c.Id == companyId)
                .Select(c => c.CompanyName)
                .FirstOrDefaultAsync()
            ?? Loc.T("Current Company");

        var shifts = await _context
            .DepartmentShifts.AsNoTracking()
            .Include(x => x.Days)
            .Include(x => x.Departments)
            .Include(x => x.Employees)
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync();

        var departments = await _context
            .Departments.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && x.DeletedAt == null)
            .OrderBy(x => x.DepartmentName)
            .Select(x => new { x.Id, x.DepartmentName })
            .ToListAsync();

        var branches = await _context
            .BranchSites.AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.IsActive && b.DeletedAt == null)
            .OrderBy(b => b.SiteName)
            .Select(b => new { b.Id, b.SiteName })
            .ToListAsync();
        Branches = branches.Select(b => new BranchOption { Id = b.Id, Name = b.SiteName }).ToList();

        var branchNames = branches.ToDictionary(b => b.Id, b => b.SiteName);
        var employees = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.DeletedAt == null && e.IsActive)
            .OrderBy(e => e.FullName)
            .Select(e => new
            {
                e.Id,
                e.FullName,
                e.BranchId,
                e.DepartmentId,
            })
            .ToListAsync();

        var departmentNames = departments.ToDictionary(x => x.Id, x => x.DepartmentName);

        // Active shifts that already hold each department / employee.
        var departmentOwner = shifts
            .Where(x => x.IsActive)
            .SelectMany(x => x.Departments.Select(d => (d.DepartmentId, x.Id, x.Name)))
            .ToDictionary(x => x.DepartmentId, x => (ShiftId: x.Id, ShiftName: x.Name));
        var employeeOwner = shifts
            .Where(x => x.IsActive)
            .SelectMany(x =>
                x.Employees.Select(e => (e.EmployeeId, x.Id, x.Name, x.AssignmentType))
            )
            .ToDictionary(
                x => x.EmployeeId,
                x => (ShiftId: x.Id, ShiftName: x.Name, Type: x.AssignmentType)
            );

        Departments = departments
            .Select(d => new DepartmentOption
            {
                Id = d.Id,
                Name = d.DepartmentName,
                ShiftId = departmentOwner.TryGetValue(d.Id, out var a) ? a.ShiftId : null,
                ShiftName = departmentOwner.TryGetValue(d.Id, out var b) ? b.ShiftName : null,
            })
            .ToList();

        Employees = employees
            .Select(e => new EmployeeOption
            {
                Id = e.Id,
                Name = string.IsNullOrWhiteSpace(e.FullName)
                    ? Loc.T("Employee #{0}", e.Id)
                    : e.FullName!,
                BranchId = e.BranchId,
                BranchName = branchNames.GetValueOrDefault(e.BranchId, string.Empty),
                DepartmentName = departmentNames.GetValueOrDefault(e.DepartmentId, string.Empty),
                // Only a dedicated employee shift blocks the choice; a general shift given from
                // the Employee List is simply replaced.
                ShiftId =
                    employeeOwner.TryGetValue(e.Id, out var s)
                    && s.Type == ShiftAssignmentType.Employee
                        ? s.ShiftId
                        : null,
                ShiftName =
                    employeeOwner.TryGetValue(e.Id, out var t)
                    && t.Type == ShiftAssignmentType.Employee
                        ? t.ShiftName
                        : null,
            })
            .ToList();

        var employeeLookup = Employees.ToDictionary(x => x.Id);
        Shifts = shifts
            .Select(x => new ShiftRow
            {
                Shift = x,
                AssignmentType = ShiftAssignmentType.Normalize(x.AssignmentType),
                DepartmentNames = x
                    .Departments.Select(d =>
                        departmentNames.GetValueOrDefault(d.DepartmentId, Loc.T("(removed)"))
                    )
                    .OrderBy(n => n)
                    .ToList(),
                DepartmentIds = x.Departments.Select(d => d.DepartmentId).ToList(),
                EmployeeNames = x
                    .Employees.Select(e =>
                        employeeLookup.TryGetValue(e.EmployeeId, out var emp)
                            ? emp.Name
                                + (
                                    string.IsNullOrEmpty(emp.BranchName)
                                        ? ""
                                        : $" ({emp.BranchName})"
                                )
                            : Loc.T("(inactive employee)")
                    )
                    .OrderBy(n => n)
                    .ToList(),
                EmployeeId = x.Employees.Select(e => (long?)e.EmployeeId).FirstOrDefault(),
                WorkingSummary = Summarise(x),
            })
            .ToList();
    }

    private static string Summarise(DepartmentShift shift)
    {
        string Short(DayOfWeek d) => Loc.T(d.ToString()[..3]);
        var working = WeekOrder
            .Where(d => shift.Days.Any(x => x.DayOfWeek == d && x.IsWorkingDay))
            .ToList();
        var rest = WeekOrder.Where(d => !working.Contains(d)).ToList();

        // One shared time range is shown once; otherwise the times are left to the edit form.
        var times = working
            .Select(d => shift.Days.First(x => x.DayOfWeek == d))
            .Select(x =>
                x.StartTime.HasValue && x.EndTime.HasValue
                    ? $"{ShiftTime.Format(x.StartTime)}–{ShiftTime.Format(x.EndTime)} ({x.WorkingHours:0.##}h)"
                    : $"{x.WorkingHours:0.##}h"
            )
            .Distinct()
            .ToList();
        var timeText =
            times.Count == 1 ? $" · {times[0]}"
            : times.Count > 1 ? " · " + Loc.T("Times vary by day")
            : "";

        return Loc.T(
                "Working: {0}",
                working.Count == 0 ? Loc.T("none") : string.Join(", ", working.Select(Short))
            )
            + " · "
            + Loc.T(
                "Rest: {0}",
                rest.Count == 0 ? Loc.T("none") : string.Join(", ", rest.Select(Short))
            )
            + timeText;
    }

    // =========================================================
    // CREATE OR UPDATE
    // =========================================================

    private sealed record ParsedDay(
        DayOfWeek Day,
        bool IsWorking,
        TimeSpan? Start,
        TimeSpan? End,
        decimal Hours
    );

    public async Task<IActionResult> OnPostSaveAsync()
    {
        if (!await PayrollPageAccess.HasAsync(_navigation, User, "department-shifts",
            access => Input.Id == 0 ? access.CanCreate : access.CanEdit,
            HttpContext.RequestAborted, "HR_MANAGER", "SUPER_ADMIN", "SYSTEM_DEVELOPER")) return Forbid();
        var companyId = GetCompanyId();
        var name = Input.Name?.Trim() ?? string.Empty;
        var type = ShiftAssignmentType.Normalize(Input.AssignmentType);
        Input.DepartmentIds ??= new();
        Input.Days ??= new();

        if (name.Length == 0)
            ModelState.AddModelError("Input.Name", Loc.T("Shift name is required."));

        if (
            await _context.DepartmentShifts.AnyAsync(x =>
                x.CompanyId == companyId && x.Id != Input.Id && x.Name.ToLower() == name.ToLower()
            )
        )
            ModelState.AddModelError(
                "Input.Name",
                Loc.T("A shift named '{0}' already exists.", name)
            );

        // ---- weekly pattern: exactly seven weekdays; working days need a start and end time ----
        var submitted = new Dictionary<DayOfWeek, ShiftDayInput>();
        foreach (var day in Input.Days)
        {
            if (day.DayOfWeek < 0 || day.DayOfWeek > 6)
            {
                ModelState.AddModelError("", Loc.T("A shift referred to an invalid weekday."));
                break;
            }
            submitted[(DayOfWeek)day.DayOfWeek] = day;
        }

        var days = new Dictionary<DayOfWeek, ParsedDay>();
        foreach (var d in Enum.GetValues<DayOfWeek>())
        {
            if (!submitted.TryGetValue(d, out var input) || !input.IsWorkingDay)
            {
                days[d] = new ParsedDay(d, false, null, null, 0m);
                continue;
            }

            if (
                !ShiftTime.TryParse(input.StartTime, out var start)
                || !ShiftTime.TryParse(input.EndTime, out var end)
            )
            {
                ModelState.AddModelError(
                    "",
                    Loc.T("{0}: enter a start time and an end time.", Loc.T(d.ToString()))
                );
                days[d] = new ParsedDay(d, true, null, null, 0m);
                continue;
            }

            var hours = ShiftTime.Hours(start, end);
            if (hours <= 0)
                ModelState.AddModelError(
                    "",
                    Loc.T(
                        "{0}: the end time must be different from the start time.",
                        Loc.T(d.ToString())
                    )
                );
            days[d] = new ParsedDay(d, true, start, end, hours);
        }
        if (!days.Values.Any(x => x.IsWorking))
            ModelState.AddModelError("", Loc.T("A shift needs at least one working day."));

        if (
            Input.RestDayDeductionDays < 0
            || Input.RestDayDeductionDays > 1
            || Input.HolidayDeductionDays < 0
            || Input.HolidayDeductionDays > 1
        )
            ModelState.AddModelError(
                "",
                Loc.T("Rest day / holiday deduction must be between 0 and 1 day.")
            );

        // ---- assignment: departments / one employee / nobody. An inactive shift applies to nobody ----
        var departmentIds =
            type == ShiftAssignmentType.Department && Input.IsActive
                ? Input.DepartmentIds.Distinct().ToList()
                : new List<long>();

        var validDepartments = await _context
            .Departments.Where(x => x.CompanyId == companyId && departmentIds.Contains(x.Id))
            .Select(x => new { x.Id, x.DepartmentName })
            .ToListAsync();
        if (validDepartments.Count != departmentIds.Count)
            ModelState.AddModelError(
                "",
                Loc.T("One or more selected departments do not belong to this company.")
            );

        var departmentConflicts = await _context
            .DepartmentShiftDepartments.Where(a =>
                a.CompanyId == companyId
                && a.ShiftId != Input.Id
                && departmentIds.Contains(a.DepartmentId)
            )
            .Join(
                _context.DepartmentShifts.Where(s => s.IsActive),
                a => a.ShiftId,
                s => s.Id,
                (a, s) => new { a.DepartmentId, s.Name }
            )
            .ToListAsync();
        foreach (var conflict in departmentConflicts)
        {
            var dept = validDepartments.FirstOrDefault(x => x.Id == conflict.DepartmentId);
            ModelState.AddModelError(
                "",
                Loc.T(
                    "{0} is already assigned to shift '{1}'. A department can only have one shift.",
                    dept?.DepartmentName ?? Loc.T("A department"),
                    conflict.Name
                )
            );
        }

        long? employeeId = null;
        string? employeeName = null;

        Input.EmployeeIds ??= new();

        var selectedEmployeeIds = new List<long>();

        List<DepartmentShiftEmployee> replacedGeneralAssignments = new();

        if (type == ShiftAssignmentType.Employee && Input.IsActive)
        {
            if (!Input.EmployeeId.HasValue || Input.EmployeeId.Value <= 0)
            {
                ModelState.AddModelError("", Loc.T("Select the employee this shift is for."));
            }
            else
            {
                selectedEmployeeIds.Add(Input.EmployeeId.Value);
            }
        }
        else if (type == ShiftAssignmentType.None && Input.IsActive && !Input.IsDefault)
        {
            selectedEmployeeIds = Input.EmployeeIds.Where(x => x > 0).Distinct().ToList();
        }

        // Validate all selected employees belong to this company and are active.
        var validEmployees =
            selectedEmployeeIds.Count == 0
                ? new List<EmployeeOption>()
                : await _context
                    .Employees.AsNoTracking()
                    .Where(x =>
                        x.CompanyId == companyId
                        && x.DeletedAt == null
                        && x.IsActive
                        && selectedEmployeeIds.Contains(x.Id)
                    )
                    .Select(x => new EmployeeOption
                    {
                        Id = x.Id,
                        Name = x.FullName ?? $"Employee #{x.Id}",
                    })
                    .ToListAsync();

        if (validEmployees.Count != selectedEmployeeIds.Count)
        {
            ModelState.AddModelError(
                "",
                Loc.T(
                    "One or more selected employees are invalid or do not belong to this company."
                )
            );
        }

        // For a dedicated employee shift, keep the existing audit name.
        if (type == ShiftAssignmentType.Employee && validEmployees.Count == 1)
        {
            employeeId = validEmployees[0].Id;
            employeeName = validEmployees[0].Name;
        }

        // Check whether selected employees already have another active shift.
        if (selectedEmployeeIds.Count > 0)
        {
            var currentAssignments = await (
                from a in _context.DepartmentShiftEmployees
                join s in _context.DepartmentShifts on a.ShiftId equals s.Id
                where
                    a.CompanyId == companyId
                    && selectedEmployeeIds.Contains(a.EmployeeId)
                    && a.ShiftId != Input.Id
                    && s.IsActive
                select new
                {
                    Assignment = a,
                    a.EmployeeId,
                    ShiftName = s.Name,
                    s.AssignmentType,
                }
            ).ToListAsync();

            foreach (var current in currentAssignments)
            {
                var selectedEmployee = validEmployees.FirstOrDefault(x =>
                    x.Id == current.EmployeeId
                );

                var selectedName =
                    selectedEmployee?.Name ?? Loc.T("Employee #{0}", current.EmployeeId);

                if (current.AssignmentType == ShiftAssignmentType.Employee)
                {
                    ModelState.AddModelError(
                        "",
                        Loc.T(
                            "{0} already has the dedicated shift '{1}'.",
                            selectedName,
                            current.ShiftName
                        )
                    );
                }
                else
                {
                    // A general shift assignment can be replaced by another general shift.
                    replacedGeneralAssignments.Add(current.Assignment);
                }
            }
        }

        if (!ModelState.IsValid)
        {
            IsSuccess = false;
            var errors = ModelState
                .Values.SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Distinct()
                .ToList();
            Message =
                errors.Count > 0
                    ? string.Join(" ", errors)
                    : Loc.T("Please check your inputs and try again.");
            await LoadAsync();
            return Page();
        }

        DepartmentShift shift;
        List<AuditChange> changes;
        var isCreate = Input.Id == 0;
        var previousType = ShiftAssignmentType.None;

        if (isCreate)
        {
            shift = new DepartmentShift { CompanyId = companyId };
            _context.DepartmentShifts.Add(shift);
            changes = new();
        }
        else
        {
            shift =
                await _context
                    .DepartmentShifts.Include(x => x.Days)
                    .Include(x => x.Departments)
                    .Include(x => x.Employees)
                    .FirstOrDefaultAsync(x => x.Id == Input.Id && x.CompanyId == companyId)
                ?? throw new InvalidOperationException("Shift not found.");
            previousType = ShiftAssignmentType.Normalize(shift.AssignmentType);
            changes = await DescribeChangesAsync(
                shift,
                name,
                type,
                days,
                departmentIds,
                employeeId,
                companyId
            );
        }

        shift.Name = name;
        shift.Description = string.IsNullOrWhiteSpace(Input.Description)
            ? null
            : Input.Description.Trim();
        shift.AssignmentType = type;
        shift.ObservePublicHolidays = Input.ObservePublicHolidays;
        shift.RestDayDeductionDays = decimal.Round(Input.RestDayDeductionDays, 2);
        shift.HolidayDeductionDays = decimal.Round(Input.HolidayDeductionDays, 2);
        shift.IsActive = Input.IsActive;
        shift.UpdatedAt = isCreate ? null : DateTime.UtcNow;

        // Weekly pattern: update the seven day rows in place (add any that are missing).
        foreach (var d in Enum.GetValues<DayOfWeek>())
        {
            var row = shift.Days.FirstOrDefault(x => x.DayOfWeek == d);
            if (row == null)
                shift.Days.Add(row = new DepartmentShiftDay { DayOfWeek = d });
            row.IsWorkingDay = days[d].IsWorking;
            row.StartTime = days[d].Start;
            row.EndTime = days[d].End;
            row.WorkingHours = days[d].Hours; // calculated from the start and end time
        }

        // Departments: drop the ones no longer selected, add the new ones.
        foreach (
            var gone in shift
                .Departments.Where(x => !departmentIds.Contains(x.DepartmentId))
                .ToList()
        )
            shift.Departments.Remove(gone);
        foreach (
            var depId in departmentIds.Where(depId =>
                shift.Departments.All(x => x.DepartmentId != depId)
            )
        )
            shift.Departments.Add(
                new DepartmentShiftDepartment { CompanyId = companyId, DepartmentId = depId }
            );

        // Employees. Employee shift: exactly the chosen employee. General (None) shift: keep the
        // employees given this shift from the Employee List, unless it used to be an employee
        // shift. Department shift or inactive shift: nobody.
        var isDefaultShift = type == ShiftAssignmentType.None && Input.IsActive && Input.IsDefault;

        shift.IsDefault = isDefaultShift;

        var keepEmployees = new List<long>();

        if (Input.IsActive && !isDefaultShift)
        {
            if (type == ShiftAssignmentType.Employee && employeeId.HasValue)
            {
                keepEmployees.Add(employeeId.Value);
            }
            else if (type == ShiftAssignmentType.None)
            {
                keepEmployees.AddRange(selectedEmployeeIds);
            }
        }

        try
        {
            // Only one active company default shift is allowed.
            // Clear the previous default before saving the newly selected one.
            if (isDefaultShift)
            {
                var previousDefaults = await _context
                    .DepartmentShifts.Where(x =>
                        x.CompanyId == companyId && x.IsActive && x.IsDefault && x.Id != shift.Id
                    )
                    .ToListAsync();

                foreach (var previousDefault in previousDefaults)
                {
                    previousDefault.IsDefault = false;
                    previousDefault.UpdatedAt = DateTime.UtcNow;
                }
            }

            // An employee's general shift is replaced by the dedicated one: free the slot first.
            if (replacedGeneralAssignments.Count > 0)
            {
                _context.DepartmentShiftEmployees.RemoveRange(replacedGeneralAssignments);
                await _context.SaveChangesAsync();
            }

            foreach (
                var gone in shift
                    .Employees.Where(x => !keepEmployees.Contains(x.EmployeeId))
                    .ToList()
            )
                shift.Employees.Remove(gone);
            foreach (
                var empId in keepEmployees.Where(empId =>
                    shift.Employees.All(x => x.EmployeeId != empId)
                )
            )
                shift.Employees.Add(
                    new DepartmentShiftEmployee { CompanyId = companyId, EmployeeId = empId }
                );

            // Save first so a new shift has its Id for the audit trail.
            await _context.SaveChangesAsync();

            if (isCreate)
                changes = DescribeCreate(
                    shift,
                    type,
                    days,
                    validDepartments.Select(x => x.DepartmentName),
                    employeeName
                );

            _audit.RecordChanges(
                "DepartmentShift",
                isCreate ? AuditAction.Create : AuditAction.Update,
                shift.Id,
                isCreate ? $"Created shift '{shift.Name}'" : $"Updated shift '{shift.Name}'",
                "Department Shift",
                changes
            );
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            IsSuccess = false;
            Message = Loc.T(
                "The shift could not be saved. A department or employee may already belong to another shift."
            );
            return RedirectToPage();
        }

        IsSuccess = true;
        Message = isCreate
            ? Loc.T("Shift created successfully.")
            : Loc.T("Shift updated successfully.");
        return RedirectToPage();
    }

    // DEACTIVATE: the shift stops applying and its departments / employees go back to the
    // department shift or company working calendar.
    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        if (!await PayrollPageAccess.HasAsync(_navigation, User, "department-shifts", access => access.CanDelete,
            HttpContext.RequestAborted, "HR_MANAGER", "SUPER_ADMIN", "SYSTEM_DEVELOPER")) return Forbid();
        var companyId = GetCompanyId();
        var shift = await _context
            .DepartmentShifts.Include(x => x.Departments)
            .Include(x => x.Employees)
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId);

        if (shift == null)
        {
            IsSuccess = false;
            Message = Loc.T("Shift not found.");
            return RedirectToPage();
        }

        var wasActive = shift.IsActive;
        var releasedDepartments = shift.Departments.Count;
        var releasedEmployees = shift.Employees.Count;
        shift.IsActive = false;
        shift.IsDefault = false;
        shift.UpdatedAt = DateTime.UtcNow;
        _context.DepartmentShiftDepartments.RemoveRange(shift.Departments);
        _context.DepartmentShiftEmployees.RemoveRange(shift.Employees);

        // The Delete button deactivates (the shift and its history stay), but to the user it is a
        // deletion, so it is recorded as one.
        if (wasActive)
            _audit.RecordChanges(
                "DepartmentShift",
                AuditAction.Delete,
                shift.Id,
                $"Deleted (deactivated) shift '{shift.Name}'",
                "Department Shift",
                new List<AuditChange>
                {
                    new() { Field = "Name", OldValue = shift.Name },
                    new()
                    {
                        Field = "Assignment",
                        OldValue = ShiftAssignmentType.Label(shift.AssignmentType),
                    },
                    new()
                    {
                        Field = "Active",
                        OldValue = true,
                        NewValue = false,
                    },
                    new()
                    {
                        Field = "Departments released",
                        OldValue = releasedDepartments,
                        NewValue = 0,
                    },
                    new()
                    {
                        Field = "Employees released",
                        OldValue = releasedEmployees,
                        NewValue = 0,
                    },
                }
            );

        await _context.SaveChangesAsync();
        IsSuccess = true;
        Message = Loc.T(
            "Shift '{0}' has been deactivated. Its default designation and employee/department assignments have been released.",
            shift.Name
        );
        return RedirectToPage();
    }

    // =========================================================
    // AUDIT HELPERS
    // =========================================================

    // Department names for the audit trail. The audit page shows nothing longer than 180
    // characters, so a long list is cut to "A, B, C and 7 more" instead of being hidden.
    private static string AuditNames(IEnumerable<string> names)
    {
        var sorted = names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        if (sorted.Count == 0)
            return "None";
        var text = string.Join(", ", sorted);
        if (text.Length <= 170)
            return text;
        var kept = new List<string>();
        var length = 0;
        foreach (var name in sorted)
        {
            if (length + name.Length + 2 > 140)
                break;
            kept.Add(name);
            length += name.Length + 2;
        }
        return $"{string.Join(", ", kept)} and {sorted.Count - kept.Count} more";
    }

    private static string DayText(bool working, TimeSpan? start, TimeSpan? end, decimal hours) =>
        !working ? "Rest day"
        : start.HasValue && end.HasValue
            ? $"Working {ShiftTime.Format(start)}–{ShiftTime.Format(end)} ({hours:0.##}h)"
        : $"Working ({hours:0.##}h)";

    private static List<AuditChange> DescribeCreate(
        DepartmentShift shift,
        string type,
        Dictionary<DayOfWeek, ParsedDay> days,
        IEnumerable<string> departmentNames,
        string? employeeName
    )
    {
        var list = new List<AuditChange>
        {
            new() { Field = "Name", NewValue = shift.Name },
            new() { Field = "Assignment", NewValue = ShiftAssignmentType.Label(type) },
            new() { Field = "Observe public holidays", NewValue = shift.ObservePublicHolidays },
            new() { Field = "Rest day deduction (days)", NewValue = shift.RestDayDeductionDays },
            new() { Field = "Holiday deduction (days)", NewValue = shift.HolidayDeductionDays },
            new() { Field = "Default shift", NewValue = shift.IsDefault },
        };
        if (type == ShiftAssignmentType.Department)
            list.Add(
                new AuditChange { Field = "Departments", NewValue = AuditNames(departmentNames) }
            );
        if (type == ShiftAssignmentType.Employee)
            list.Add(new AuditChange { Field = "Employee", NewValue = employeeName });
        foreach (var d in WeekOrder)
            list.Add(
                new AuditChange
                {
                    Field = d.ToString(),
                    NewValue = DayText(
                        days[d].IsWorking,
                        days[d].Start,
                        days[d].End,
                        days[d].Hours
                    ),
                }
            );
        return list;
    }

    private async Task<List<AuditChange>> DescribeChangesAsync(
        DepartmentShift before,
        string newName,
        string newType,
        Dictionary<DayOfWeek, ParsedDay> days,
        List<long> newDepartmentIds,
        long? newEmployeeId,
        long companyId
    )
    {
        var changes = new List<AuditChange>();
        void Add(string field, object? o, object? n)
        {
            if (!Equals(o, n))
                changes.Add(
                    new AuditChange
                    {
                        Field = field,
                        OldValue = o,
                        NewValue = n,
                    }
                );
        }

        Add("Name", before.Name, newName);
        Add(
            "Assignment",
            ShiftAssignmentType.Label(before.AssignmentType),
            ShiftAssignmentType.Label(newType)
        );
        Add("Observe public holidays", before.ObservePublicHolidays, Input.ObservePublicHolidays);
        Add(
            "Rest day deduction (days)",
            before.RestDayDeductionDays,
            decimal.Round(Input.RestDayDeductionDays, 2)
        );
        Add(
            "Holiday deduction (days)",
            before.HolidayDeductionDays,
            decimal.Round(Input.HolidayDeductionDays, 2)
        );
        Add("Active", before.IsActive, Input.IsActive);
        Add(
            "Default shift",
            before.IsDefault,
            newType == ShiftAssignmentType.None && Input.IsActive && Input.IsDefault
        );

        foreach (var d in WeekOrder)
        {
            var old = before.Days.FirstOrDefault(x => x.DayOfWeek == d);
            var neu = days[d];
            Add(
                d.ToString(),
                DayText(
                    old?.IsWorkingDay ?? false,
                    old?.StartTime,
                    old?.EndTime,
                    old?.WorkingHours ?? 0
                ),
                DayText(neu.IsWorking, neu.Start, neu.End, neu.Hours)
            );
        }

        var oldIds = before.Departments.Select(x => x.DepartmentId).OrderBy(x => x).ToList();
        var newIds = newDepartmentIds.OrderBy(x => x).ToList();
        if (!oldIds.SequenceEqual(newIds))
        {
            var allIds = oldIds.Concat(newIds).Distinct().ToList();
            var departmentNames = await _context
                .Departments.AsNoTracking()
                .Where(d => d.CompanyId == companyId && allIds.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, d => d.DepartmentName);
            string Names(IEnumerable<long> ids) =>
                AuditNames(
                    ids.Select(id => departmentNames.GetValueOrDefault(id) ?? $"Department #{id}")
                );
            Add("Departments", Names(oldIds), Names(newIds));
        }

        if (before.AssignmentType == ShiftAssignmentType.Employee || newEmployeeId.HasValue)
        {
            var oldEmployeeId = before.Employees.Select(x => (long?)x.EmployeeId).FirstOrDefault();
            if (oldEmployeeId != newEmployeeId)
            {
                var ids = new[] { oldEmployeeId, newEmployeeId }
                    .Where(x => x.HasValue)
                    .Select(x => x!.Value)
                    .ToList();
                var names = await _context
                    .Employees.AsNoTracking()
                    .Where(e => e.CompanyId == companyId && ids.Contains(e.Id))
                    .ToDictionaryAsync(e => e.Id, e => e.FullName);
                string? Name(long? id) => id.HasValue ? names.GetValueOrDefault(id.Value) : null;
                Add("Employee", Name(oldEmployeeId), Name(newEmployeeId));
            }
        }
        return changes;
    }

    // =========================================================
    // VIEW MODELS
    // =========================================================

    public sealed class ShiftRow
    {
        public DepartmentShift Shift { get; set; } = null!;
        public string AssignmentType { get; set; } = ShiftAssignmentType.None;
        public List<string> DepartmentNames { get; set; } = new();
        public List<long> DepartmentIds { get; set; } = new();
        public List<string> EmployeeNames { get; set; } = new();
        public long? EmployeeId { get; set; }
        public string WorkingSummary { get; set; } = string.Empty;
    }

    public sealed class DepartmentOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public long? ShiftId { get; set; }
        public string? ShiftName { get; set; }
    }

    public sealed class BranchOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public sealed class EmployeeOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public long BranchId { get; set; }
        public string BranchName { get; set; } = string.Empty;
        public string DepartmentName { get; set; } = string.Empty;
        public long? ShiftId { get; set; }
        public string? ShiftName { get; set; }
    }

    public class ShiftInputModel
    {
        public long Id { get; set; }

        [Required(ErrorMessage = "Shift name is required")]
        [MaxLength(100)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        /// <summary>Department, Employee or None (see ShiftAssignmentType).</summary>
        public string AssignmentType { get; set; } = ShiftAssignmentType.Department;

        public bool ObservePublicHolidays { get; set; } = true;

        public decimal RestDayDeductionDays { get; set; }

        public decimal HolidayDeductionDays { get; set; }

        public bool IsActive { get; set; } = true;

        public List<long> DepartmentIds { get; set; } = new();

        /// <summary>The employee of an Employee shift.</summary>
        public long? EmployeeId { get; set; }

        public List<ShiftDayInput> Days { get; set; } = new();

        /// <summary>
        /// Only applies when AssignmentType is None.
        /// When true, this is the company's default fallback shift.
        /// </summary>
        public bool IsDefault { get; set; }

        /// <summary>
        /// Optional employees assigned to a general (None) shift.
        /// An empty list leaves the shift available for assignment from Employee List.
        /// </summary>
        public List<long> EmployeeIds { get; set; } = new();
    }

    public class ShiftDayInput
    {
        public int DayOfWeek { get; set; }
        public bool IsWorkingDay { get; set; }

        /// <summary>"HH:mm" from the time inputs.</summary>
        public string? StartTime { get; set; }
        public string? EndTime { get; set; }
    }
}
