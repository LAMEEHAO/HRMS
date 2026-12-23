using HrmsLogin.Services.Localization;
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
    public Dictionary<long, int> AssignmentHeadcounts { get; private set; } = [];
    public List<HistoryRow> History { get; private set; } = [];
    public DateOnly? EarliestReactivationDate { get; private set; }
    public ScheduledEmployeeAssignment? ScheduledAssignment { get; private set; }
    public DateOnly CompanyToday { get; private set; }
    public List<ExitHistoryRow> Exits { get; private set; } = [];
    public bool CanEdit { get; private set; }
    public bool CanViewAssetClearance { get; private set; }
    public bool CanAssignSalary { get; private set; }
    public sealed record GradeBandInfo(decimal? Min, decimal? Max);
    public Dictionary<long, GradeBandInfo> GradeSalaryBands { get; private set; } = [];
    public decimal? CurrentBasicSalary { get; private set; }
    [BindProperty(SupportsGet = true)] public string Action { get; set; } = "assignment";
    [BindProperty(SupportsGet = true)] public string? SourceModule { get; set; }
    [BindProperty] public LifecycleInput Input { get; set; } = new();
    public string Title => Action switch
    {
        "exit" => Loc.T("Exit management & history"),
        "reactivate" => Loc.T("Reactivate employee"),
        "history" => Loc.T("Assignment history"),
        _ => Loc.T("Assignment & history")
    };
    public string PrimaryActionLabel => Action switch
    {
        "reactivate" => Loc.T("Reactivate employee"),
        "assignment" => Loc.T("Save assignment change"),
        _ => Title
    };
    public sealed record SupervisorOption(long Id, string Label, int GradeLevel, long PositionId);
    public sealed record SupervisorPositionGroup(long PositionId, string PositionTitle, string GradeName, int GradeLevel, List<SupervisorOption> Supervisors);
    public List<SupervisorPositionGroup> SupervisorGroups { get; private set; } = [];
    public int HighestActiveGradeLevel { get; private set; }
    public sealed record HistoryRow(DateOnly From, DateOnly? To, string Position, string Department, string Grade, string Branch, string? Supervisor, string? Remarks);
    public sealed record ExitHistoryRow(
        long Id,
        DateOnly? NoticeDate,
        DateOnly? LastWorkingDate,
        string? ExitType,
        string? Reason,
        string? ClearanceStatus,
        string? AssetClearanceStatus,
        string? Notes,
        DateTimeOffset? CompletedAt,
        DateTimeOffset CreatedAt);
    public bool InReactivationPopup => Action == "reactivate" && Request.Query["popup"] == "1";
    public string? PopupDestination { get; private set; }
    public bool IsExitWorkflow => Action is "exit" or "reactivate";
    private long _company;
    private List<long>? _allowedEmployees;

    private async Task<bool> AccessAsync(CancellationToken ct)
    {
        if (Action is not ("assignment" or "exit" or "reactivate" or "history")) return false;
        if (RetiredModuleSlugs.IsEmploymentManagement(SourceModule))
        {
            SourceModule = RetiredModuleSlugs.EmploymentManagementSlug;
            Action = "assignment";
        }
        if (RetiredModuleSlugs.IsEmployeeExit(SourceModule))
            SourceModule = RetiredModuleSlugs.EmployeeExitSlug;
        if (User.GetCompanyId() is not { } companyId) return false;
        _company = companyId;
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;
        var assetClearance=await navigation.GetModuleAccessAsync(User,AssetExitClearanceService.Slug,ct);
        CanViewAssetClearance=assetClearance?.DataScope is "COMPANY" or "ORGANIZATION";
        var canViewSensitive = navigation.IsDatabaseDriven
            ? await navigation.GetModuleAccessAsync(User, "employee-list", ct) is
              {
                  CanViewSensitive: true,
                  DataScope: ModuleSetupConstants.DataScopeCompany or ModuleSetupConstants.DataScopeOrganization
              }
            : User.IsInRole("SUPER_ADMIN") || User.IsInRole("HR_MANAGER");
        CanAssignSalary = canViewSensitive && await PayrollPageAccess.HasAsync(
            navigation, User, "bonus", a => a.CanApprove, ct, "SUPER_ADMIN", "HR_MANAGER");
        var slug = Action switch { "exit" or "reactivate" => RetiredModuleSlugs.EmployeeExitSlug, "history" => "team-assignment-history", _ => RetiredModuleSlugs.EmploymentManagementSlug };
        if (SourceModule != null)
        {
            var allowed = Action switch {
                "assignment" => new[] { RetiredModuleSlugs.EmploymentManagementSlug },
                "history" => new[] { "team-assignment-history" },
                "exit" => new[] { RetiredModuleSlugs.EmployeeExitSlug },
                _ => new[] { RetiredModuleSlugs.EmployeeExitSlug }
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
        CanEdit = Action == "assignment"
            ? EmployeeLifecycleService.CanEditAssignments(access) && _allowedEmployees == null
            : access.CanEdit && _allowedEmployees == null && Action != "history";
        return true;
    }

    public async Task<IActionResult> OnGetAsync(string roleDashboard, long? id, CancellationToken ct, bool editSchedule = false)
    {
        if (!await AccessAsync(ct)) return Forbid();
        if (Definition.Slug != roleDashboard) return RedirectToPage(new { roleDashboard = Definition.Slug, Action, SourceModule, id, popup = InReactivationPopup ? "1" : null });
        await LoadAsync(id, ct);
        if (id.HasValue && Employee == null) return NotFound();
        if (Employee != null) Input = new LifecycleInput { EmployeeId = Employee.Id, RowVersion = Convert.ToBase64String(Employee.RowVersion),
            BranchId = Employee.BranchId, PositionId = Employee.PositionId, SuperiorId = Employee.SuperiorId,
            EffectiveDate = CompanyToday, NoticeDate = Employee.ResignationDate ?? CompanyToday, LastWorkingDate = Employee.LastWorkingDate };
        if (editSchedule && ScheduledAssignment is { CompletedAt: null } pending && Employee != null)
            Input = EmployeeLifecycleService.ToAssignmentInput(pending, Input.RowVersion);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string roleDashboard, string? operation, CancellationToken ct)
    {
        if (!await AccessAsync(ct) || !CanEdit) return Forbid();
        var cancelInPlace = Action == "assignment" && operation == "cancel-schedule"
            && Request.GetTypedHeaders().Accept?.Any(value => value.MediaType.Value == "application/json") == true;
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            if (Action == "assignment")
            {
                if (operation == "cancel-schedule")
                {
                    await lifecycle.CancelScheduleAsync(Input.EmployeeId, Input.ScheduledVersion ?? "", ct);
                    var message = Loc.T("Scheduled assignment cancelled.");
                    if (cancelInPlace) return new JsonResult(new { message });
                    TempData["AssignmentScheduleMessage"] = message;
                    return RedirectToPage(null, null, new { roleDashboard, action = Action, SourceModule, id = Input.EmployeeId }, "assignment-history-heading");
                }
                var prevGrade = await db.Employees.AsNoTracking()
                    .Where(e => e.Id == Input.EmployeeId && e.CompanyId == _company && e.DeletedAt == null)
                    .Select(e => new { e.JobGradeId, e.JobGrade.GradeLevel })
                    .SingleOrDefaultAsync(ct);
                var targetPos = await db.Positions.AsNoTracking()
                    .Where(p => p.Id == Input.PositionId && p.CompanyId == _company && p.DeletedAt == null)
                    .Select(p => new { p.JobGradeId, p.JobGrade.GradeLevel, p.JobGrade.GradeCode, p.PositionTitle })
                    .SingleOrDefaultAsync(ct);

                var scheduled = await lifecycle.ChangeAsync(Input, ct);
                if (scheduled)
                {
                    if (CanAssignSalary && prevGrade != null && targetPos != null && targetPos.JobGradeId != prevGrade.JobGradeId)
                    {
                        var isPromotion = targetPos.GradeLevel > prevGrade.GradeLevel;
                        var defaultReason = isPromotion
                            ? $"Promotion to {targetPos.PositionTitle} ({targetPos.GradeCode})"
                            : $"Job grade change to {targetPos.PositionTitle} ({targetPos.GradeCode})";
                        TempData["SalaryHandoffUrl"] = Url.Page("/Payroll/RewardAssignment", new
                        {
                            openSalary = true,
                            employeeId = Input.EmployeeId,
                            effectiveDate = Input.EffectiveDate.ToString("yyyy-MM-dd"),
                            reason = defaultReason
                        });
                        TempData["SalaryHandoffNote"] = Loc.T(
                            "Job grade scheduled to change to {0} on {1}. Basic salary will stay unchanged until updated in Reward Assignments.",
                            targetPos.GradeCode,
                            Input.EffectiveDate.ToString("dd MMM yyyy")
                        );
                        TempData["SalaryHandoffAction"] = Loc.T("Assign new salary →");
                    }
                    TempData["SuccessMessage"] = Loc.T("Assignment change scheduled.");
                    return RedirectToPage(new { roleDashboard, action = Action, SourceModule, id = Input.EmployeeId });
                }
            }
            else if (Action == "reactivate") await lifecycle.ReactivateAsync(Input, ct);
            else if (Action == "exit" && operation is "notice" or "exit") await lifecycle.ExitAsync(Input, operation == "notice", ct);
            else return BadRequest();
            TempData["SuccessMessage"] = Action == "reactivate" ? Loc.T("Employee reactivated. Review linked login access separately.") : Loc.T("Employee lifecycle action saved.");
            if (InReactivationPopup)
            {
                PopupDestination = Url.Page("/Dashboard/EmployeeList", new { roleDashboard, scope = "company" });
                if (PopupDestination is not null) return Page();
            }
            return RedirectToPage("/Dashboard/EmployeeList", new { roleDashboard, scope = "company", openDetailsId = Input.EmployeeId });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateConcurrencyException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var message = ex is EmployeeRuleException ? ex.Message : Loc.T("This record changed or conflicts with existing history. Refresh and try again.");
            if (cancelInPlace) return new JsonResult(new { message }) { StatusCode = 409 };
            ModelState.AddModelError("", message);
            await LoadAsync(Input.EmployeeId, ct);
            return Page();
        }
    }

    private async Task LoadAsync(long? id, CancellationToken ct)
    {
        var scoped = db.Employees.AsNoTracking().Where(e => e.CompanyId == _company && e.DeletedAt == null);
        if (_allowedEmployees != null) scoped = scoped.Where(e => _allowedEmployees.Contains(e.Id));
        Employees = await scoped.OrderBy(e => e.FullName).ToListAsync(ct);
        Employee = await scoped.Include(e => e.EmploymentStatus)
            .Include(e => e.Branch).Include(e => e.Position).Include(e => e.Department).Include(e => e.JobGrade)
            .SingleOrDefaultAsync(e => e.Id == id, ct);
        Branches = await db.BranchSites.AsNoTracking().Where(b => b.CompanyId == _company && b.IsActive && b.DeletedAt == null).OrderBy(b => b.SiteName).ToListAsync(ct);
        Positions = await db.Positions.AsNoTracking().Include(p => p.Department).Include(p => p.JobGrade).Include(p => p.ReportsToPosition).Where(p => p.CompanyId == _company && p.IsActive && p.DeletedAt == null).OrderBy(p => p.PositionTitle).ToListAsync(ct);
        Reasons = Action == "exit"
            ? await db.ReferenceValues.AsNoTracking().Where(r => r.ReferenceType.TypeCode == "EXIT_REASON"
                && (r.CompanyId == null || r.CompanyId == _company) && r.IsActive && r.DeletedAt == null).OrderBy(r => r.SortOrder).ToListAsync(ct)
            : await lifecycle.AssignmentReasonsAsync(ct);
        ExitTypes = await db.ReferenceValues.AsNoTracking().Where(r => r.ReferenceType.TypeCode == "EXIT_TYPE" && (r.CompanyId == null || r.CompanyId == _company) && r.IsActive && r.DeletedAt == null).ToListAsync(ct);
        CompanyToday = await lifecycle.TodayAsync(ct);
        if (Employee == null) return;
        if (Action == "reactivate")
            EarliestReactivationDate = await lifecycle.EarliestReactivationDateAsync(Employee, ct);
        if (Action == "assignment" && CanEdit)
        {
            var latestSchedule = await db.ScheduledEmployeeAssignments.AsNoTracking()
                .Where(s => s.CompanyId == _company && s.EmployeeId == Employee.Id)
                .OrderBy(s => s.CompletedAt == null ? 0 : 1)
                .ThenByDescending(s => s.RequestedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
            if (latestSchedule is { CompletedAt: null } || latestSchedule?.Failure != null)
                ScheduledAssignment = latestSchedule;

            AssignmentHeadcounts = await db.Employees.AsNoTracking()
                .Where(e => e.CompanyId == _company && e.IsActive && e.DeletedAt == null && e.Id != id)
                .GroupBy(e => e.PositionId).ToDictionaryAsync(group => group.Key, group => group.Count(), ct);

            if (CanAssignSalary)
            {
                GradeSalaryBands = await db.CompanyJobGrades.AsNoTracking()
                    .Where(g => g.CompanyId == _company && g.IsActive && g.DeletedAt == null)
                    .ToDictionaryAsync(g => g.JobGradeId, g => new GradeBandInfo(g.MinimumSalary, g.MaximumSalary), ct);

                CurrentBasicSalary = await db.Set<EmployeeSalaryHistory>().AsNoTracking()
                    .Where(h => h.EmployeeId == Employee.Id && h.EffectiveFrom <= CompanyToday && (h.EffectiveTo == null || h.EffectiveTo >= CompanyToday))
                    .OrderByDescending(h => h.EffectiveFrom)
                    .Select(h => (decimal?)h.BasicSalary)
                    .FirstOrDefaultAsync(ct);
            }
        }
        Dependencies = await lifecycle.ExitDependenciesAsync(Employee.Id, ct);
        var downlineIds = (await lifecycle.DownlineAsync(Employee.Id, ct)).ToHashSet();
        var maxOtherGrade = await db.Employees.AsNoTracking()
            .Where(e => e.CompanyId == _company && e.Id != Employee.Id && e.IsActive && e.DeletedAt == null)
            .Select(e => (int?)e.JobGrade.GradeLevel)
            .MaxAsync(ct) ?? 0;
        HighestActiveGradeLevel = maxOtherGrade;

        var supervisorRows = await (from e in db.Employees.AsNoTracking()
            join p in db.Positions.AsNoTracking() on e.PositionId equals p.Id
            join g in db.JobGrades.AsNoTracking() on p.JobGradeId equals g.Id
            where e.CompanyId == _company && e.IsActive && e.DeletedAt == null
                  && e.Id != Employee.Id
                  && !downlineIds.Contains(e.Id)
            orderby g.GradeLevel descending, p.PositionTitle, e.FullName
            select new
            {
                e.Id,
                e.EmployeeNo,
                FullName = e.FullName ?? "Employee",
                PositionId = p.Id,
                p.PositionTitle,
                g.GradeName,
                g.GradeLevel
            }).ToListAsync(ct);

        SupervisorGroups = supervisorRows
            .GroupBy(x => new { x.PositionId, x.PositionTitle, x.GradeName, x.GradeLevel })
            .Select(grp => new SupervisorPositionGroup(
                grp.Key.PositionId,
                grp.Key.PositionTitle,
                grp.Key.GradeName,
                grp.Key.GradeLevel,
                grp.Select(x => new SupervisorOption(x.Id, $"{x.EmployeeNo} · {x.FullName}", x.GradeLevel, x.PositionId)).ToList()
            ))
            .ToList();
        if (!IsExitWorkflow)
        {
            History = await (from h in db.EmployeeAssignmentHistories.AsNoTracking()
                join p in db.Positions on h.PositionId equals p.Id join d in db.Departments on h.DepartmentId equals d.Id
                join g in db.JobGrades on h.JobGradeId equals g.Id join b in db.BranchSites on h.BranchId equals b.Id
                where h.EmployeeId == Employee.Id && h.CompanyId == _company && h.DeletedAt == null orderby h.EffectiveFrom descending
                select new HistoryRow(h.EffectiveFrom,h.EffectiveTo,p.PositionTitle,d.DepartmentName,g.GradeCode,b.SiteName,
                    db.Employees.Where(s => s.Id == h.SuperiorId).Select(s => s.FullName).FirstOrDefault(),h.Remarks)).ToListAsync(ct);
        }
        else if (Action == "exit")
        {
            Exits = await db.EmployeeExits.AsNoTracking()
                .Where(x => x.EmployeeId == Employee.Id && x.DeletedAt == null)
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => new ExitHistoryRow(
                    x.Id,
                    x.NoticeDate,
                    x.LastWorkingDate,
                    db.ReferenceValues.Where(value => value.Id == x.ExitTypeId).Select(value => value.ValueName).FirstOrDefault(),
                    db.ReferenceValues.Where(value => value.Id == x.ExitReasonId).Select(value => value.ValueName).FirstOrDefault(),
                    db.ReferenceValues.Where(value => value.Id == x.ClearanceStatusId).Select(value => value.ValueName).FirstOrDefault(),
                    CanViewAssetClearance ? db.Set<AssetExitClearance>()
                        .Where(value => value.EmployeeExitId == x.Id && value.CompanyId == _company)
                        .Select(value => value.Status == "COMPLETED" &&
                            (value.CompletedExitVersion == null || value.CompletedExitVersion != x.RowVersion)
                                ? "REVIEW_REQUIRED" : value.Status).FirstOrDefault() : null,
                    x.InterviewNotes,
                    x.CompletedAt,
                    x.CreatedAt))
                .ToListAsync(ct);
        }
    }
}
