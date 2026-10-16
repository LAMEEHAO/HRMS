using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.ShiftSetup;

[Authorize]
public sealed class ShiftSetupModel : PageModel
{
    private readonly HrmsDbContext _context;
    private readonly ICurrentCompanyContext _companyContext;

    public ShiftSetupModel(HrmsDbContext context, ICurrentCompanyContext companyContext)
    {
        _context = context;
        _companyContext = companyContext;
    }

    public List<ShiftAssignment> Assignments { get; private set; } = [];
    public List<ShiftRosterEntry> Rosters { get; private set; } = [];
    public List<EmployeeOption> Employees { get; private set; } = [];

    public string? Message { get; private set; }
    public string? ErrorMessage { get; private set; }

    public sealed class EmployeeOption
    {
        public long Id { get; set; }
        public string FullName { get; set; } = "";
        public long DepartmentId { get; set; }
    }

    [BindProperty]
    public AssignmentInput Assignment { get; set; } = new();

    [BindProperty]
    public long? EditingAssignmentId { get; set; }

    [BindProperty]
    public RosterInput Roster { get; set; } = new();

    public sealed class AssignmentInput
    {
        public string Name { get; set; } = "";
        public long? DepartmentId { get; set; }
        public long? EmployeeId { get; set; }
        public long? BranchId { get; set; }
        public int DayOfWeek { get; set; } = 1;
        public bool IsWorkingDay { get; set; } = true;
        public TimeOnly? StartTime { get; set; }
        public TimeOnly? EndTime { get; set; }
        public int BreakMinutes { get; set; }
        public DateOnly EffectiveFrom { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public DateOnly? EffectiveTo { get; set; }
    }

    public sealed class RosterInput
    {
        public long EmployeeId { get; set; }
        public DateOnly WorkDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
        public bool IsRestDay { get; set; }
        public string? ShiftName { get; set; }
        public TimeOnly? StartTime { get; set; }
        public TimeOnly? EndTime { get; set; }
        public int BreakMinutes { get; set; }
        public string? Notes { get; set; }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadPageAsync();
        return Page();
    }

    public async Task<IActionResult> OnGetEditAssignmentAsync(long id)
    {
        long companyId = _companyContext.RequireCompanyId();

        var item = await _context
            .ShiftAssignments.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId && x.IsActive);

        if (item == null)
        {
            TempData["ShiftError"] = "The active shift assignment was not found.";
            return RedirectToPage();
        }

        EditingAssignmentId = item.Id;

        Assignment = new AssignmentInput
        {
            Name = item.Name,
            DepartmentId = item.DepartmentId,
            EmployeeId = item.EmployeeId,
            BranchId = item.BranchId,
            DayOfWeek = item.DayOfWeek,
            IsWorkingDay = item.IsWorkingDay,
            StartTime = item.StartTime,
            EndTime = item.EndTime,
            BreakMinutes = item.BreakMinutes,
            EffectiveFrom = item.EffectiveFrom,
            EffectiveTo = item.EffectiveTo,
        };

        await LoadPageAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAssignmentAsync()
    {
        long companyId = _companyContext.RequireCompanyId();

        Assignment.Name = Assignment.Name.Trim();

        if (string.IsNullOrWhiteSpace(Assignment.Name))
            return await FailAsync("Enter a shift assignment name.");

        if (Assignment.DayOfWeek is < 0 or > 6)
            return await FailAsync("Select a valid weekday.");

        // This page supports either a department or an employee target.
        if (Assignment.DepartmentId.HasValue == Assignment.EmployeeId.HasValue)
        {
            return await FailAsync("Choose exactly one target: a department or an employee.");
        }

        if (
            Assignment.EffectiveTo.HasValue
            && Assignment.EffectiveTo.Value < Assignment.EffectiveFrom
        )
        {
            return await FailAsync("The end date cannot be earlier than the start date.");
        }

        if (Assignment.BreakMinutes < 0)
            return await FailAsync("Break minutes cannot be negative.");

        if (Assignment.IsWorkingDay)
        {
            if (!Assignment.StartTime.HasValue || !Assignment.EndTime.HasValue)
            {
                return await FailAsync("A working shift requires a start time and end time.");
            }

            double durationMinutes = (
                Assignment.EndTime.Value.ToTimeSpan() - Assignment.StartTime.Value.ToTimeSpan()
            ).TotalMinutes;

            if (durationMinutes <= 0)
                durationMinutes += 24 * 60;

            if (Assignment.BreakMinutes >= durationMinutes)
                return await FailAsync("Break duration must be shorter than the shift.");
        }
        else
        {
            Assignment.StartTime = null;
            Assignment.EndTime = null;
            Assignment.BreakMinutes = 0;
        }

        if (Assignment.DepartmentId is long departmentId)
        {
            bool departmentExists = await _context.Departments.AnyAsync(d =>
                d.CompanyId == companyId && d.Id == departmentId
            );

            if (!departmentExists)
                return await FailAsync("The selected department was not found in this company.");
        }

        if (Assignment.EmployeeId is long employeeId)
        {
            bool employeeExists = await _context.Employees.AnyAsync(e =>
                e.CompanyId == companyId && e.Id == employeeId
            );

            if (!employeeExists)
                return await FailAsync("The selected employee was not found in this company.");
        }

        if (Assignment.BranchId is long branchId)
        {
            bool branchExists = await _context.BranchSites.AnyAsync(b =>
                b.CompanyId == companyId && b.Id == branchId
            );

            if (!branchExists)
                return await FailAsync("The selected branch was not found in this company.");
        }

        ShiftAssignment? entity = null;

        if (EditingAssignmentId.HasValue)
        {
            entity = await _context.ShiftAssignments.FirstOrDefaultAsync(x =>
                x.Id == EditingAssignmentId.Value && x.CompanyId == companyId && x.IsActive
            );

            if (entity == null)
                return await FailAsync("The active shift assignment could not be found.");
        }

        if (entity == null)
        {
            entity = new ShiftAssignment { CompanyId = companyId, IsActive = true };

            _context.ShiftAssignments.Add(entity);
        }

        entity.BranchId = Assignment.BranchId;
        entity.DepartmentId = Assignment.DepartmentId;
        entity.EmployeeId = Assignment.EmployeeId;
        entity.Name = Assignment.Name;
        entity.DayOfWeek = Assignment.DayOfWeek;
        entity.IsWorkingDay = Assignment.IsWorkingDay;
        entity.StartTime = Assignment.StartTime;
        entity.EndTime = Assignment.EndTime;
        entity.BreakMinutes = Assignment.BreakMinutes;
        entity.EffectiveFrom = Assignment.EffectiveFrom;
        entity.EffectiveTo = Assignment.EffectiveTo;

        await _context.SaveChangesAsync();

        TempData["ShiftMessage"] = EditingAssignmentId.HasValue
            ? "Shift assignment updated."
            : "Shift assignment created.";

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSaveRosterAsync()
    {
        long companyId = _companyContext.RequireCompanyId();

        bool employeeExists = await _context.Employees.AnyAsync(e =>
            e.CompanyId == companyId && e.Id == Roster.EmployeeId
        );

        if (!employeeExists)
            return await FailAsync("The selected employee was not found in this company.");

        if (Roster.BreakMinutes < 0)
            return await FailAsync("Break minutes cannot be negative.");

        if (!Roster.IsRestDay)
        {
            if (!Roster.StartTime.HasValue || !Roster.EndTime.HasValue)
            {
                return await FailAsync("A roster shift requires a start time and end time.");
            }

            double durationMinutes = (
                Roster.EndTime.Value.ToTimeSpan() - Roster.StartTime.Value.ToTimeSpan()
            ).TotalMinutes;

            if (durationMinutes <= 0)
                durationMinutes += 24 * 60;

            if (Roster.BreakMinutes >= durationMinutes)
                return await FailAsync("Break duration must be shorter than the shift.");
        }
        else
        {
            Roster.StartTime = null;
            Roster.EndTime = null;
            Roster.BreakMinutes = 0;
        }

        bool alreadyExists = await _context.ShiftRosterEntries.AnyAsync(r =>
            r.CompanyId == companyId
            && r.EmployeeId == Roster.EmployeeId
            && r.WorkDate == Roster.WorkDate
        );

        if (alreadyExists)
        {
            return await FailAsync(
                "A roster entry already exists for this employee and date. "
                    + "Edit that entry rather than creating a duplicate."
            );
        }

        var entity = new ShiftRosterEntry
        {
            CompanyId = companyId,
            EmployeeId = Roster.EmployeeId,
            WorkDate = Roster.WorkDate,
            IsRestDay = Roster.IsRestDay,
            ShiftName = Roster.IsRestDay ? null : Roster.ShiftName?.Trim(),
            StartTime = Roster.StartTime,
            EndTime = Roster.EndTime,
            BreakMinutes = Roster.BreakMinutes,
            Notes = Roster.Notes?.Trim(),
        };

        _context.ShiftRosterEntries.Add(entity);
        await _context.SaveChangesAsync();

        TempData["ShiftMessage"] = "Roster entry saved.";
        return RedirectToPage();
    }

    private async Task<IActionResult> FailAsync(string message)
    {
        TempData["ShiftError"] = message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeactivateAssignmentAsync(long id)
    {
        long companyId = _companyContext.RequireCompanyId();

        var item = await _context.ShiftAssignments.FirstOrDefaultAsync(x =>
            x.Id == id && x.CompanyId == companyId && x.IsActive
        );

        if (item == null)
            return await FailAsync("The active shift assignment was not found.");

        item.IsActive = false;

        await _context.SaveChangesAsync();

        TempData["ShiftMessage"] =
            "Shift assignment deactivated. Existing roster records were preserved.";

        return RedirectToPage();
    }

    private async Task LoadPageAsync()
    {
        long companyId = _companyContext.RequireCompanyId();

        Assignments = await _context
            .ShiftAssignments.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.DayOfWeek)
            .ThenBy(x => x.Name)
            .ToListAsync();

        Rosters = await _context
            .ShiftRosterEntries.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.WorkDate)
            .Take(100)
            .ToListAsync();

        Employees = await _context
            .Employees.AsNoTracking()
            .Where(e => e.CompanyId == companyId)
            .OrderBy(e => e.FullName)
            .Select(e => new EmployeeOption
            {
                Id = e.Id,
                FullName = e.FullName,
                DepartmentId = e.DepartmentId,
            })
            .ToListAsync();

        Message = TempData["ShiftMessage"] as string;
        ErrorMessage = TempData["ShiftError"] as string;
    }
}
