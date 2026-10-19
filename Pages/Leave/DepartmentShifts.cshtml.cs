using System.ComponentModel.DataAnnotations;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Leave;

/// <summary>
/// Create work shifts for departments. A shift says which weekdays are working days and which
/// are rest days, whether public holidays are observed, and how many days of salary are deducted
/// for a rest day / holiday that falls inside an unpaid leave. Every employee in an assigned
/// department follows the shift for leave-day counting and payroll proration.
/// </summary>
[Authorize]
public class DepartmentShiftsModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _currentCompanyContext;
    private readonly IHrmsAuditWriter _audit;

    public DepartmentShiftsModel(
        HrmsDbContext context,
        ICurrentCompanyContext currentCompanyContext,
        IHrmsAuditWriter audit
    )
    {
        _context = context;
        _currentCompanyContext = currentCompanyContext;
        _audit = audit;
    }

    public string CurrentCompanyName { get; set; } = string.Empty;
    public List<ShiftRow> Shifts { get; set; } = new();
    public List<DepartmentOption> Departments { get; set; } = new();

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

    public async Task OnGetAsync() => await LoadAsync();

    private async Task LoadAsync()
    {
        var companyId = GetCompanyId();

        CurrentCompanyName =
            await _context
                .Companies.Where(c => c.Id == companyId)
                .Select(c => c.CompanyName)
                .FirstOrDefaultAsync()
            ?? "Current Company";

        var shifts = await _context
            .DepartmentShifts.AsNoTracking()
            .Include(x => x.Days)
            .Include(x => x.Departments)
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

        var assignedTo = shifts
            .Where(x => x.IsActive)
            .SelectMany(x => x.Departments.Select(d => (d.DepartmentId, x.Id, x.Name)))
            .ToDictionary(x => x.DepartmentId, x => (ShiftId: x.Id, ShiftName: x.Name));

        Departments = departments
            .Select(d => new DepartmentOption
            {
                Id = d.Id,
                Name = d.DepartmentName,
                ShiftId = assignedTo.TryGetValue(d.Id, out var a) ? a.ShiftId : null,
                ShiftName = assignedTo.TryGetValue(d.Id, out var b) ? b.ShiftName : null,
            })
            .ToList();

        var names = departments.ToDictionary(x => x.Id, x => x.DepartmentName);
        Shifts = shifts
            .Select(x => new ShiftRow
            {
                Shift = x,
                DepartmentNames = x
                    .Departments.Select(d => names.GetValueOrDefault(d.DepartmentId, "(removed)"))
                    .OrderBy(n => n)
                    .ToList(),
                DepartmentIds = x.Departments.Select(d => d.DepartmentId).ToList(),
                WorkingSummary = Summarise(x),
            })
            .ToList();
    }

    private static string Summarise(DepartmentShift shift)
    {
        string Short(DayOfWeek d) => d.ToString()[..3];
        var working = WeekOrder
            .Where(d => shift.Days.Any(x => x.DayOfWeek == d && x.IsWorkingDay))
            .ToList();
        var rest = WeekOrder.Where(d => !working.Contains(d)).ToList();
        return $"Working: {(working.Count == 0 ? "none" : string.Join(", ", working.Select(Short)))}"
            + $" · Rest: {(rest.Count == 0 ? "none" : string.Join(", ", rest.Select(Short)))}";
    }

    // CREATE OR UPDATE
    public async Task<IActionResult> OnPostSaveAsync()
    {
        var companyId = GetCompanyId();
        var name = Input.Name?.Trim() ?? string.Empty;
        Input.DepartmentIds ??= new();
        Input.Days ??= new();

        if (name.Length == 0)
            ModelState.AddModelError("Input.Name", "Shift name is required.");

        if (
            await _context.DepartmentShifts.AnyAsync(x =>
                x.CompanyId == companyId && x.Id != Input.Id && x.Name.ToLower() == name.ToLower()
            )
        )
            ModelState.AddModelError("Input.Name", $"A shift named '{name}' already exists.");

        // Exactly seven distinct weekdays, hours within range.
        var days = new Dictionary<DayOfWeek, ShiftDayInput>();
        foreach (var day in Input.Days)
        {
            if (day.DayOfWeek < 0 || day.DayOfWeek > 6)
            {
                ModelState.AddModelError("", "A shift referred to an invalid weekday.");
                break;
            }
            days[(DayOfWeek)day.DayOfWeek] = day;
        }
        foreach (var d in Enum.GetValues<DayOfWeek>())
        {
            if (!days.TryGetValue(d, out var input))
            {
                days[d] = new ShiftDayInput { DayOfWeek = (int)d, IsWorkingDay = false };
                continue;
            }
            if (input.IsWorkingDay && (input.WorkingHours <= 0 || input.WorkingHours > 24))
                ModelState.AddModelError("", $"{d}: working hours must be between 0 and 24.");
        }
        if (!days.Values.Any(x => x.IsWorkingDay))
            ModelState.AddModelError("", "A shift needs at least one working day.");

        if (
            Input.RestDayDeductionDays < 0
            || Input.RestDayDeductionDays > 1
            || Input.HolidayDeductionDays < 0
            || Input.HolidayDeductionDays > 1
        )
            ModelState.AddModelError(
                "",
                "Rest day / holiday deduction must be between 0 and 1 day."
            );

        // Departments must belong to this company, and can only be in one shift.
        var departmentIds = Input.DepartmentIds.Distinct().ToList();
        if (!Input.IsActive)
            departmentIds.Clear(); // an inactive shift applies to nobody
        var validDepartments = await _context
            .Departments.Where(x => x.CompanyId == companyId && departmentIds.Contains(x.Id))
            .Select(x => new { x.Id, x.DepartmentName })
            .ToListAsync();
        if (validDepartments.Count != departmentIds.Count)
            ModelState.AddModelError(
                "",
                "One or more selected departments do not belong to this company."
            );

        var taken = await _context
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
        foreach (var conflict in taken)
        {
            var dept = validDepartments.FirstOrDefault(x => x.Id == conflict.DepartmentId);
            ModelState.AddModelError(
                "",
                $"{dept?.DepartmentName ?? "A department"} is already assigned to shift '{conflict.Name}'. A department can only have one shift."
            );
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
                    : "Please check your inputs and try again.";
            await LoadAsync();
            return Page();
        }

        DepartmentShift shift;
        List<AuditChange> changes;
        var isCreate = Input.Id == 0;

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
                    .FirstOrDefaultAsync(x => x.Id == Input.Id && x.CompanyId == companyId)
                ?? throw new InvalidOperationException("Shift not found.");
            changes = DescribeChanges(shift, name, days, departmentIds);
        }

        shift.Name = name;
        shift.Description = string.IsNullOrWhiteSpace(Input.Description)
            ? null
            : Input.Description.Trim();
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
            row.IsWorkingDay = days[d].IsWorkingDay;
            row.WorkingHours = days[d].IsWorkingDay ? decimal.Round(days[d].WorkingHours, 2) : 0m;
        }

        // Department assignments: drop the ones no longer selected, add the new ones.
        foreach (
            var gone in shift
                .Departments.Where(x => !departmentIds.Contains(x.DepartmentId))
                .ToList()
        )
            shift.Departments.Remove(gone);
        foreach (
            var id in departmentIds.Where(depId =>
                shift.Departments.All(x => x.DepartmentId != depId)
            )
        )
            shift.Departments.Add(
                new DepartmentShiftDepartment { CompanyId = companyId, DepartmentId = id }
            );

        try
        {
            // Save first so a new shift has its Id for the audit trail.
            await _context.SaveChangesAsync();

            if (isCreate)
                changes = DescribeCreate(
                    shift,
                    days,
                    validDepartments.Select(x => x.DepartmentName)
                );

            _audit.RecordChanges(
                "DepartmentShift",
                isCreate ? AuditAction.Create : AuditAction.Update,
                shift.Id,
                isCreate
                    ? $"Created department shift '{shift.Name}'"
                    : $"Updated department shift '{shift.Name}'",
                "Department Shift",
                changes
            );
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            IsSuccess = false;
            Message =
                "The shift could not be saved. A department may already belong to another shift.";
            return RedirectToPage();
        }

        IsSuccess = true;
        Message = isCreate ? "Shift created successfully." : "Shift updated successfully.";
        return RedirectToPage();
    }

    // DEACTIVATE: the shift stops applying and its departments go back to the company working calendar.
    public async Task<IActionResult> OnPostDeleteAsync(long id)
    {
        var companyId = GetCompanyId();
        var shift = await _context.DepartmentShifts.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId
        );

        if (shift == null)
        {
            IsSuccess = false;
            Message = "Shift not found.";
            return RedirectToPage();
        }

        var wasActive = shift.IsActive;
        shift.IsActive = false;
        shift.UpdatedAt = DateTime.UtcNow;
        var released = await _context
            .DepartmentShiftDepartments.Where(x => x.ShiftId == shift.Id)
            .ToListAsync();
        _context.DepartmentShiftDepartments.RemoveRange(released);

        if (wasActive)
            _audit.RecordChanges(
                "DepartmentShift",
                AuditAction.Update,
                shift.Id,
                $"Deactivated department shift '{shift.Name}'",
                "Department Shift",
                new List<AuditChange>
                {
                    new()
                    {
                        Field = "Active",
                        OldValue = true,
                        NewValue = false,
                    },
                    new()
                    {
                        Field = "Departments released",
                        OldValue = released.Count,
                        NewValue = 0,
                    },
                }
            );

        await _context.SaveChangesAsync();
        IsSuccess = true;
        Message =
            $"Shift '{shift.Name}' has been deactivated. Its departments now follow the company working calendar.";
        return RedirectToPage();
    }

    // =========================================================
    // AUDIT HELPERS
    // =========================================================

    private static string DayText(bool working, decimal hours) =>
        working ? $"Working ({hours:0.##}h)" : "Rest day";

    private static List<AuditChange> DescribeCreate(
        DepartmentShift shift,
        Dictionary<DayOfWeek, ShiftDayInput> days,
        IEnumerable<string> departmentNames
    )
    {
        var list = new List<AuditChange>
        {
            new() { Field = "Name", NewValue = shift.Name },
            new() { Field = "Observe public holidays", NewValue = shift.ObservePublicHolidays },
            new() { Field = "Rest day deduction (days)", NewValue = shift.RestDayDeductionDays },
            new() { Field = "Holiday deduction (days)", NewValue = shift.HolidayDeductionDays },
            new()
            {
                Field = "Departments",
                NewValue = string.Join(", ", departmentNames.OrderBy(x => x)),
            },
        };
        foreach (var d in WeekOrder)
            list.Add(
                new AuditChange
                {
                    Field = d.ToString(),
                    NewValue = DayText(days[d].IsWorkingDay, days[d].WorkingHours),
                }
            );
        return list;
    }

    private List<AuditChange> DescribeChanges(
        DepartmentShift before,
        string newName,
        Dictionary<DayOfWeek, ShiftDayInput> days,
        List<long> newDepartmentIds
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
        foreach (var d in WeekOrder)
        {
            var old = before.Days.FirstOrDefault(x => x.DayOfWeek == d);
            var neu = days[d];
            Add(
                d.ToString(),
                DayText(old?.IsWorkingDay ?? false, old?.WorkingHours ?? 0),
                DayText(neu.IsWorkingDay, neu.WorkingHours)
            );
        }
        var oldIds = before.Departments.Select(x => x.DepartmentId).OrderBy(x => x).ToList();
        var newIds = newDepartmentIds.OrderBy(x => x).ToList();
        if (!oldIds.SequenceEqual(newIds))
            Add("Departments", $"{oldIds.Count} department(s)", $"{newIds.Count} department(s)");
        return changes;
    }

    // =========================================================
    // VIEW MODELS
    // =========================================================

    public sealed class ShiftRow
    {
        public DepartmentShift Shift { get; set; } = null!;
        public List<string> DepartmentNames { get; set; } = new();
        public List<long> DepartmentIds { get; set; } = new();
        public string WorkingSummary { get; set; } = string.Empty;
    }

    public sealed class DepartmentOption
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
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

        public bool ObservePublicHolidays { get; set; } = true;
        public decimal RestDayDeductionDays { get; set; }
        public decimal HolidayDeductionDays { get; set; }

        public bool IsActive { get; set; } = true;

        public List<long> DepartmentIds { get; set; } = new();
        public List<ShiftDayInput> Days { get; set; } = new();
    }

    public class ShiftDayInput
    {
        public int DayOfWeek { get; set; }
        public bool IsWorkingDay { get; set; }
        public decimal WorkingHours { get; set; } = 8m;
    }
}
