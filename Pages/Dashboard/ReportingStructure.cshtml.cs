using HrmsLogin.Services.Localization;
using System.Globalization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ReportingStructureModel(HrmsDbContext db, INavigationPermissionService navigation, EmployeeLifecycleService lifecycle) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool TeamOnly { get; private set; }
    public string Scope => TeamOnly ? "team" : "company";
    [BindProperty(SupportsGet=true)] public string? Search { get; set; }
    [BindProperty(SupportsGet=true)] public string? Department { get; set; }
    [BindProperty(SupportsGet=true)] public string View { get; set; } = "hierarchy";
    [BindProperty(SupportsGet=true)] public long? ReviewEmployeeId { get; set; }
    public IReadOnlyList<ReportingRow> Rows { get; private set; } = [];
    public IReadOnlyList<ReportingRow> ChartRows { get; private set; } = [];
    public IReadOnlyList<ReportingRow> ReviewRows { get; private set; } = [];
    public IReadOnlyList<string> Departments { get; private set; } = [];
    public IReadOnlyDictionary<long,int> DirectReportCounts { get; private set; } = new Dictionary<long,int>();
    public IReadOnlySet<long> UnassignedLeafIds { get; private set; } = new HashSet<long>();
    public bool CanExport { get; private set; }
    public bool CanChangeReportingLine { get; private set; }
    public IReadOnlyList<ReferenceValue> AssignmentReasons { get; private set; } = [];
    public IReadOnlyDictionary<long, byte[]> AssignmentVersions { get; private set; } = new Dictionary<long, byte[]>();
    public IReadOnlyDictionary<long, long[]> EligibleSupervisorIds { get; private set; } = new Dictionary<long, long[]>();
    public IReadOnlyList<ReportingPerson> SupervisorOptions { get; private set; } = [];
    private HashSet<long> _inScopeIds = [];
    public DateOnly AssignmentDate { get; private set; }
    public string CompanyName { get; private set; } = "";
    public string? CompanyLogoUrl { get; private set; }
    public bool InPopup => Request.Query["popup"] == "1";
    public string? PopupRoute => InPopup ? "1" : null;
    public int Total { get; private set; }
    public int Issues { get; private set; }
    public async Task<IActionResult> OnGetAsync(string roleDashboard,string scope,CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store, private";
        if(scope is not ("team" or "company")||User.GetCompanyId() is not { } company)return Forbid();
        Definition=(await navigation.GetDefinitionAsync(User,ct))!;
        if(Definition is null)return Forbid();
        if(!string.Equals(roleDashboard,Definition.Slug,StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(new{roleDashboard=Definition.Slug,scope,Search,Department,View,ReviewEmployeeId,popup=PopupRoute});
        var access=await navigation.GetModuleAccessAsync(User,scope=="team"?"team-employee-list":"employee-list",ct);
        if(access is null)return Forbid();
        CanExport=access.CanExport;
        var branding=await db.Companies.AsNoTracking().Where(c=>c.Id==company&&c.DeletedAt==null)
            .Select(c=>new { c.CompanyName,c.LogoUrl }).SingleOrDefaultAsync(ct);
        CompanyName=branding?.CompanyName??Loc.T("Current company");
        CompanyLogoUrl=new CompanyChoice(company,"",CompanyName,false,false){LogoUrl=branding?.LogoUrl}.DisplayLogoUrl;
        TeamOnly=scope=="team"||access.DataScope=="TEAM";
        if(!TeamOnly&&access.DataScope is not ("COMPANY" or "ORGANIZATION"))return Forbid();
        long? manager=null;
        if(TeamOnly){
            // Resolve the live account link; stale login claims must not reveal a previous employee's team.
            if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var userId))return Forbid();
            manager=await db.Users.AsNoTracking().Where(u=>u.Id==userId&&u.DeletedAt==null&&u.IsActive&&u.LockedAt==null)
                .Select(u=>u.EmployeeId).SingleOrDefaultAsync(ct);
            if(manager is null)return Forbid();
        }
        var unassigned = Loc.T("Not assigned");
        var unnamed = Loc.T("Unnamed employee");
        var people = await (
            from employee in db.Employees.AsNoTracking()
            where employee.CompanyId == company && employee.IsActive && employee.DeletedAt == null
            join department in db.Departments.AsNoTracking().Where(d => d.CompanyId == company)
                on employee.DepartmentId equals department.Id into departments
            from department in departments.DefaultIfEmpty()
            join position in db.Positions.AsNoTracking().Where(p => p.CompanyId == company)
                on employee.PositionId equals position.Id into positions
            from position in positions.DefaultIfEmpty()
            join grade in db.JobGrades.AsNoTracking()
                on ((long?)position.JobGradeId ?? employee.JobGradeId) equals grade.Id into grades
            from grade in grades.DefaultIfEmpty()
            select new ReportingPerson(employee.Id, employee.EmployeeNo ?? "—", employee.FullName ?? unnamed,
                department.DepartmentName ?? unassigned, position.PositionTitle ?? unassigned,
                employee.SuperiorId, employee.PhotoUrl, (int?)grade.GradeLevel, grade.GradeCode,
                employee.PositionId, position.ReportsToPositionId, employee.JobGrade.GradeLevel,
                (int?)position.JobGrade.GradeLevel,
                position.ReportsToPosition != null && position.ReportsToPosition.CompanyId == company
                    ? position.ReportsToPosition.PositionTitle : null))
            .ToListAsync(ct);
        var all=EmployeeReportingStructure.Build(people,manager);
        _inScopeIds = all.Select(row => row.Person.Id).ToHashSet();
        DirectReportCounts=all.Where(r=>r.Person.SuperiorId.HasValue&&r.Person.SuperiorId!=r.Person.Id).GroupBy(r=>r.Person.SuperiorId!.Value).ToDictionary(g=>g.Key,g=>g.Count());
        if (!TeamOnly && all.Count > 1)
        {
            var highestGrade = all.Max(row => row.Person.GradeLevel);
            var topGradeEmployees = all.Where(row => row.Person.GradeLevel == highestGrade).ToArray();
            var loneLeaderId = topGradeEmployees.Length == 1 ? topGradeEmployees[0].Person.Id : (long?)null;
            UnassignedLeafIds = all.Where(row => row.Person.SuperiorId == null && !DirectReportCounts.ContainsKey(row.Person.Id)
                && row.Person.Id != loneLeaderId).Select(row => row.Person.Id).ToHashSet();
        }
        ReviewRows = all.Where(row => row.Issue != null)
            .OrderBy(row => row.Person.Name).ThenBy(row => row.Person.Number).ToArray();
        Total=all.Count;Issues=ReviewRows.Count;
        if (!ReviewRows.Any(row => row.Person.Id == ReviewEmployeeId)) ReviewEmployeeId = null;
        Departments=all.Select(r=>r.Person.Department).Distinct().OrderBy(x=>x).ToArray();
        View = View is "list" or "position" ? View : "hierarchy";
        if (View == "hierarchy")
        {
            var assignment = await navigation.GetModuleAccessAsync(User, RetiredModuleSlugs.EmploymentManagementSlug, ct);
            CanChangeReportingLine = EmployeeLifecycleService.CanEditAssignments(assignment);
        }
        Rows=all.Where(r=>(string.IsNullOrWhiteSpace(Search)||r.Person.Name.Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase)||r.Person.Number.Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase))
            &&(string.IsNullOrEmpty(Department)||r.Person.Department==Department)).ToArray();
        ChartRows = Rows;
        if (View == "hierarchy" && Rows.Count > 0 && !string.IsNullOrWhiteSpace(Search))
        {
            // Present only in-scope managers as search context. The filtered Rows remain the export and list source.
            var byId = all.ToDictionary(row => row.Person.Id);
            var included = Rows.Select(row => row.Person.Id).ToHashSet();
            foreach (var match in Rows)
            {
                var row = match;
                while (row.Person.SuperiorId is { } id && byId.TryGetValue(id, out var parent) && parent.Depth < row.Depth)
                {
                    if (!included.Add(id)) break;
                    row = parent;
                }
            }
            ChartRows = all.Where(row => included.Contains(row.Person.Id)).ToArray();
        }
        if (CanChangeReportingLine && HttpMethods.IsGet(Request.Method))
        {
            var ids = ChartRows.Select(row => row.Person.Id).ToArray();
            AssignmentVersions = await db.Employees.AsNoTracking().Where(e => e.CompanyId == company && ids.Contains(e.Id))
                .ToDictionaryAsync(e => e.Id, e => e.RowVersion, ct);
            AssignmentReasons = await lifecycle.AssignmentReasonsAsync(ct);
            AssignmentDate = await lifecycle.TodayAsync(ct);
            var candidates = all.Select(row => row.Person).OrderBy(person => person.Name).ThenBy(person => person.Number).ToArray();
            EligibleSupervisorIds = EmployeeReportingStructure.EligibleSupervisors(people, ChartRows.Select(row => row.Person).ToArray(), candidates);
            var optionIds = EligibleSupervisorIds.Values.SelectMany(ids => ids).ToHashSet();
            SupervisorOptions = candidates.Where(person => optionIds.Contains(person.Id)).ToArray();
        }
        return Page();
    }

    public async Task<IActionResult> OnPostChangeSupervisorAsync(string roleDashboard, string scope, [FromForm] long? employeeId,
        [FromForm] long? supervisorId, [FromForm] string? rowVersion, [FromForm] string? effectiveDate,
        [FromForm] long? reasonId, [FromForm] bool? acknowledgeWarning, [FromForm] bool? undoUnassigned,
        [FromForm] bool? unassignConfirmed, CancellationToken ct)
    {
        if (await OnGetAsync(roleDashboard, scope, ct) is not PageResult || !CanChangeReportingLine)
            return Forbid();
        if (employeeId is not > 0 || string.IsNullOrWhiteSpace(rowVersion) || !ChartRows.Any(row => row.Person.Id == employeeId))
            return ConflictResult(Loc.T("Refresh the employee record before saving."));
        var fieldErrors = new Dictionary<string, string>();
        var clearingSupervisor = (undoUnassigned == true || unassignConfirmed == true) && supervisorId == null
            && (!ModelState.TryGetValue(nameof(supervisorId), out var supervisorState) || supervisorState.Errors.Count == 0);
        if (!clearingSupervisor
            && (supervisorId is not > 0 || !_inScopeIds.Contains(supervisorId.Value)))
            fieldErrors["supervisorId"] = Loc.T("Select another active employee from this company as supervisor.");
        if (!DateOnly.TryParseExact(effectiveDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            fieldErrors["effectiveDate"] = Loc.T("Choose today or a future date on or after the employee’s hire date.");
        if (reasonId is not > 0)
            fieldErrors["reasonId"] = Loc.T("Select reason");
        if (fieldErrors.Count > 0) return BadRequest(new { fieldErrors });
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e =>
            e.Id == employeeId && e.CompanyId == lifecycle.CompanyId && e.IsActive && e.DeletedAt == null, ct);
        if (employee == null) return ConflictResult(Loc.T("Employee is unavailable in the current company."));

        try
        {
            var scheduled = await lifecycle.ChangeAsync(new LifecycleInput
            {
                EmployeeId = employee.Id, RowVersion = rowVersion, BranchId = employee.BranchId, PositionId = employee.PositionId,
                SuperiorId = supervisorId, EffectiveDate = date, ReasonId = reasonId, AcknowledgeWarning = acknowledgeWarning == true
            }, ct);
            TempData["ReportingAssignmentMessage"] = scheduled
                ? Loc.T("Assignment change scheduled.") : Loc.T("Reporting line updated.");
            return new JsonResult(new { saved = true, scheduled });
        }
        catch (EmployeeRuleException ex)
        {
            var field = ex.Field switch
            {
                nameof(LifecycleInput.SuperiorId) => "supervisorId",
                nameof(LifecycleInput.EffectiveDate) => "effectiveDate",
                nameof(LifecycleInput.ReasonId) => "reasonId",
                _ => null
            };
            if (field is not null)
                return BadRequest(new { fieldErrors = new Dictionary<string, string> { [field] = ex.Message } });
            return ConflictResult(ex.Message, ex is AssignmentHeadcountException);
        }
        catch (DbUpdateException)
        {
            return ConflictResult(Loc.T("This record changed or conflicts with existing history. Refresh and try again."));
        }
    }

    private static JsonResult ConflictResult(string message, bool headcountWarning = false) =>
        new(new { message, headcountWarning }) { StatusCode = 409 };
    // Same scoped/export checks as the page; the client cannot supply an image URL.
    // Reuse the existing bounded company-logo loader (including SSRF protection).
    public async Task<IActionResult> OnGetExportLogoAsync(string roleDashboard, string scope, CancellationToken ct)
    {
        var result = await OnGetAsync(roleDashboard, scope, ct);
        if (result is not PageResult) return result;
        if (!CanExport || User.GetCompanyId() is not { } company) return Forbid();
        try
        {
            var logo = await CandidateFormLogo.LoadAsync(db,
                HttpContext.RequestServices.GetRequiredService<IDataProtectionProvider>(), company, CompanyLogoUrl,
                HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootPath, ct);
            return logo is null ? NotFound() : File(logo.Bytes, "image/png");
        }
        catch (EmployeeRuleException) { return BadRequest(Loc.T("The company logo could not be loaded. Check its image in Company setup.")); }
    }

}
