using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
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
    public IReadOnlyList<string> Departments { get; private set; } = [];
    public IReadOnlyDictionary<long,int> DirectReportCounts { get; private set; } = new Dictionary<long,int>();
    public int Total { get; private set; }
    public int Issues { get; private set; }
    public async Task<IActionResult> OnGetAsync(string roleDashboard,string scope,CancellationToken ct)
    {
        Response.Headers.CacheControl="no-store, private";
        if(scope is not ("team" or "company")||User.GetCompanyId() is not { } company)return Forbid();
        Definition=(await navigation.GetDefinitionAsync(User,ct))!;
        if(Definition is null)return Forbid();
        if(!string.Equals(roleDashboard,Definition.Slug,StringComparison.OrdinalIgnoreCase))
            return RedirectToPage(new{roleDashboard=Definition.Slug,scope,Search,Department,View});
        var access=await navigation.GetModuleAccessAsync(User,scope=="team"?"team-employee-list":"employee-list",ct);
        if(access is null)return Forbid();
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
        var people=await db.Employees.AsNoTracking().Where(e=>e.CompanyId==company&&e.DeletedAt==null)
            .Select(e=>new ReportingPerson(e.Id,e.EmployeeNo??"—",e.FullName??"Unnamed employee",e.Department!=null?e.Department.DepartmentName:"Not assigned",e.Position!=null?e.Position.PositionTitle:"Not assigned",e.SuperiorId,e.PhotoUrl)).ToListAsync(ct);
        var all=EmployeeReportingStructure.Build(people,manager);
        DirectReportCounts=all.Where(r=>r.Person.SuperiorId.HasValue&&r.Person.SuperiorId!=r.Person.Id).GroupBy(r=>r.Person.SuperiorId!.Value).ToDictionary(g=>g.Key,g=>g.Count());
        Total=all.Count;Issues=all.Count(r=>r.Issue!=null);
        Departments=all.Select(r=>r.Person.Department).Distinct().OrderBy(x=>x).ToArray();
        View=View=="list"?"list":"hierarchy";
        Rows=all.Where(r=>(string.IsNullOrWhiteSpace(Search)||r.Person.Name.Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase)||r.Person.Number.Contains(Search.Trim(),StringComparison.OrdinalIgnoreCase))
            &&(string.IsNullOrEmpty(Department)||r.Person.Department==Department)).ToArray();
        return Page();
    }
}
