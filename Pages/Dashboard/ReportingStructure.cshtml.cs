using HrmsLogin.Services.Localization;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class ReportingStructureModel(HrmsDbContext db, INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public bool TeamOnly { get; private set; }
    public string Scope => TeamOnly ? "team" : "company";
    [BindProperty(SupportsGet=true)] public string? Search { get; set; }
    [BindProperty(SupportsGet=true)] public string? Department { get; set; }
    [BindProperty(SupportsGet=true)] public string View { get; set; } = "hierarchy";
    public IReadOnlyList<ReportingRow> Rows { get; private set; } = [];
    public IReadOnlyList<ReportingRow> ChartRows { get; private set; } = [];
    public IReadOnlyList<string> Departments { get; private set; } = [];
    public IReadOnlyDictionary<long,int> DirectReportCounts { get; private set; } = new Dictionary<long,int>();
    public bool CanExport { get; private set; }
    public bool CanChangeReportingLine { get; private set; }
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
            return RedirectToPage(new{roleDashboard=Definition.Slug,scope,Search,Department,View,popup=PopupRoute});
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
                employee.SuperiorId, employee.PhotoUrl, (int?)grade.GradeLevel, grade.GradeCode))
            .ToListAsync(ct);
        var all=EmployeeReportingStructure.Build(people,manager);
        DirectReportCounts=all.Where(r=>r.Person.SuperiorId.HasValue&&r.Person.SuperiorId!=r.Person.Id).GroupBy(r=>r.Person.SuperiorId!.Value).ToDictionary(g=>g.Key,g=>g.Count());
        Total=all.Count;Issues=all.Count(r=>r.Issue!=null);
        Departments=all.Select(r=>r.Person.Department).Distinct().OrderBy(x=>x).ToArray();
        View = View is "list" or "position" ? View : "hierarchy";
        if (View == "hierarchy")
        {
            var assignment = await navigation.GetModuleAccessAsync(User, RetiredModuleSlugs.EmploymentManagementSlug, ct);
            CanChangeReportingLine = assignment is { CanEdit: true, DataScope: not ("SELF" or "TEAM") };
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
        return Page();
    }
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
