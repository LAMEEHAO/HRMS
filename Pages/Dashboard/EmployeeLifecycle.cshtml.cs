using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class EmployeeLifecycleModel(HrmsDbContext db, EmployeeLifecycleService lifecycle, INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public Employee? Employee { get; private set; }
    public List<Employee> Employees { get; private set; } = [];
    public List<BranchSite> Branches { get; private set; } = [];
    public List<Position> Positions { get; private set; } = [];
    public List<ReferenceValue> Reasons { get; private set; } = [];
    public List<ReferenceValue> ExitTypes { get; private set; } = [];
    public List<string> Dependencies { get; private set; } = [];
    public List<HistoryRow> History { get; private set; } = [];
    public List<EmployeeExit> Exits { get; private set; } = [];
    public bool CanEdit { get; private set; }
    [BindProperty(SupportsGet = true)] public string Action { get; set; } = "assignment";
    [BindProperty(SupportsGet = true)] public string? SourceModule { get; set; }
    [BindProperty] public LifecycleInput Input { get; set; } = new();
    public string Title => Action switch { "exit" => "Employee exit", "reactivate" => "Reactivate employee", "history" => "Assignment history", _ => "Change assignment" };
    public sealed record HistoryRow(DateOnly From, DateOnly? To, string Position, string Department, string Grade, string Branch, string? Supervisor, string? Remarks);
    private long _company;
    private List<long>? _allowedEmployees;

    private async Task<bool> AccessAsync(CancellationToken ct)
    {
        if (Action is not ("assignment" or "exit" or "reactivate" or "history")) return false;
        if (User.GetCompanyId() is not { } companyId) return false;
        _company = companyId;
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;
        var slug = Action switch { "exit" or "reactivate" => "resignation-termination", "history" => "assignment-history", _ => "assignment-transfer" };
        if (SourceModule != null)
        {
            var allowed = Action switch {
                "assignment" => new[] { "assignment-transfer", "promotion", "department-position-change" },
                "history" => new[] { "assignment-history", "team-assignment-history" },
                "exit" => new[] { "resignation-termination", "exit-details" },
                _ => new[] { "resignation-termination" }
            };
            if (!allowed.Contains(SourceModule)) return false;
            slug = SourceModule;
        }
        var access = await navigation.GetModuleAccessAsync(User, slug, ct);
        if (Action == "history" && access == null)
        {
            access = await navigation.GetModuleAccessAsync(User, "team-assignment-history", ct);
            if (access != null && long.TryParse(User.FindFirstValue("employee_id"), out var manager))
                _allowedEmployees = await lifecycle.DownlineAsync(manager, ct);
            else return false;
        }
        if (access == null) return false;
        var scope = await db.Modules.Where(m => m.Id == access.ModuleId).Select(m => m.DataScope).SingleAsync(ct);
        if (scope is "SELF" or "TEAM")
        {
            if (!long.TryParse(User.FindFirstValue("employee_id"), out var employee)) return false;
            _allowedEmployees = scope == "SELF" ? [employee] : await lifecycle.DownlineAsync(employee, ct);
        }
        CanEdit = access.CanEdit && _allowedEmployees == null && Action != "history" && slug != "exit-details";
        return true;
    }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, long? id, CancellationToken ct)
    {
        if (!await AccessAsync(ct)) return Forbid();
        if (Definition.Slug != roleDashboard) return RedirectToPage(new { roleDashboard = Definition.Slug, Action, SourceModule, id });
        await LoadAsync(id, ct);
        if (id.HasValue && Employee == null) return NotFound();
        if (Employee != null) Input = new LifecycleInput { EmployeeId = Employee.Id, RowVersion = Convert.ToBase64String(Employee.RowVersion),
            BranchId = Employee.BranchId, PositionId = Employee.PositionId, SuperiorId = Employee.SuperiorId,
            NoticeDate = Employee.ResignationDate ?? EmployeeLifecycleService.Today, LastWorkingDate = Employee.LastWorkingDate };
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string roleDashboard, string? operation, CancellationToken ct)
    {
        if (!await AccessAsync(ct) || !CanEdit) return Forbid();
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException("Review the highlighted fields.");
            if (Action == "assignment") await lifecycle.ChangeAsync(Input, ct);
            else if (Action == "reactivate") await lifecycle.ReactivateAsync(Input, ct);
            else if (Action == "exit" && operation is "notice" or "exit") await lifecycle.ExitAsync(Input, operation == "notice", ct);
            else return BadRequest();
            TempData["SuccessMessage"] = Action == "reactivate" ? "Employee reactivated. Review linked login access separately." : "Employee lifecycle action saved.";
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = "company", mode = "details", id = Input.EmployeeId });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateConcurrencyException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : "This record changed or conflicts with existing history. Refresh and try again.");
            await LoadAsync(Input.EmployeeId, ct);
            return Page();
        }
    }

    private async Task LoadAsync(long? id, CancellationToken ct)
    {
        var scoped = db.Employees.AsNoTracking().Where(e => e.CompanyId == _company && e.DeletedAt == null);
        if (_allowedEmployees != null) scoped = scoped.Where(e => _allowedEmployees.Contains(e.Id));
        Employees = await scoped.OrderBy(e => e.FullName).ToListAsync(ct);
        Employee = await scoped.Include(e => e.EmploymentStatus).SingleOrDefaultAsync(e => e.Id == id, ct);
        Branches = await db.BranchSites.AsNoTracking().Where(b => b.CompanyId == _company && b.IsActive && b.DeletedAt == null).OrderBy(b => b.SiteName).ToListAsync(ct);
        Positions = await db.Positions.AsNoTracking().Include(p => p.Department).Include(p => p.JobGrade).Where(p => p.CompanyId == _company && p.IsActive && p.DeletedAt == null).OrderBy(p => p.PositionTitle).ToListAsync(ct);
        Reasons = await db.ReferenceValues.AsNoTracking().Where(r => r.ReferenceType.TypeCode == (Action == "exit" ? "EXIT_REASON" : "EMPLOYEE_CHANGE_REASON")
            && (r.CompanyId == null || r.CompanyId == _company) && r.IsActive && r.DeletedAt == null).OrderBy(r => r.SortOrder).ToListAsync(ct);
        ExitTypes = await db.ReferenceValues.AsNoTracking().Where(r => r.ReferenceType.TypeCode == "EXIT_TYPE" && (r.CompanyId == null || r.CompanyId == _company) && r.IsActive && r.DeletedAt == null).ToListAsync(ct);
        if (Employee == null) return;
        Dependencies = await lifecycle.ExitDependenciesAsync(Employee.Id, ct);
        History = await (from h in db.EmployeeAssignmentHistories.AsNoTracking()
            join p in db.Positions on h.PositionId equals p.Id join d in db.Departments on h.DepartmentId equals d.Id
            join g in db.JobGrades on h.JobGradeId equals g.Id join b in db.BranchSites on h.BranchId equals b.Id
            where h.EmployeeId == Employee.Id && h.CompanyId == _company && h.DeletedAt == null orderby h.EffectiveFrom descending
            select new HistoryRow(h.EffectiveFrom,h.EffectiveTo,p.PositionTitle,d.DepartmentName,g.GradeCode,b.SiteName,
                db.Employees.Where(s => s.Id == h.SuperiorId).Select(s => s.FullName).FirstOrDefault(),h.Remarks)).ToListAsync(ct);
        if (Action == "exit") Exits = await db.EmployeeExits.AsNoTracking().Where(x => x.EmployeeId == Employee.Id && x.DeletedAt == null).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    }
}
