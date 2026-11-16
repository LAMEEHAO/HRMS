using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeDirectoryOrganizationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed record Scenario(Company Company, Employee Current, Employee Probation, Employee Notice,
        Employee MissingStatus, Employee Resigned, Employee Terminated, Employee Inactive, Employee Foreign, Employee Deleted);

    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        var key=Guid.NewGuid().ToString("N")[..10];var now=DateTimeOffset.UtcNow;
        var company=new Company{CompanyCode=key,CompanyName="Fictional directory company",IsActive=true,CreatedAt=now};
        var foreignCompany=new Company{CompanyCode=key+"X",CompanyName="Other fictional company",IsActive=true,CreatedAt=now};
        db.AddRange(company,foreignCompany);await db.SaveChangesAsync();
        var branch=new BranchSite{CompanyId=company.Id,SiteCode=key,SiteName="Fictional headquarters",CreatedAt=now};
        var department=new Department{CompanyId=company.Id,DepartmentCode=key,DepartmentName="Fictional department",CreatedAt=now};
        var grade=new JobGrade{GradeCode=key,GradeName="Fictional grade",CreatedAt=now};
        db.AddRange(branch,department,grade);await db.SaveChangesAsync();
        var position=new Position{CompanyId=company.Id,DepartmentId=department.Id,PositionCode=key,PositionTitle="Fictional position",CreatedAt=now};
        var type=await db.ReferenceTypes.SingleOrDefaultAsync(t=>t.TypeCode=="EMPLOYMENT_STATUS");
        if(type==null){type=new ReferenceType{TypeCode="EMPLOYMENT_STATUS",Name="Employment status",IsActive=true};db.Add(type);}
        db.Add(position);await db.SaveChangesAsync();
        var statuses=new Dictionary<string,long>();
        foreach(var code in new[]{"CONFIRMED","PROBATION","NOTICE","RESIGNED","TERMINATED"}){
            var status=await db.ReferenceValues.SingleOrDefaultAsync(r=>r.ReferenceTypeId==type.Id&&r.ValueCode==code);
            if(status==null){status=new ReferenceValue{ReferenceTypeId=type.Id,ValueCode=code,ValueName=code,IsActive=true,CreatedAt=now};db.Add(status);await db.SaveChangesAsync();}statuses[code]=status.Id;
        }
        Employee Staff(string suffix,string? status,bool active=true,long? companyId=null)=>new(){CompanyId=companyId??company.Id,EmployeeNo=key+suffix,FullName="Directory employee "+suffix,
            BranchId=branch.Id,DepartmentId=department.Id,PositionId=position.Id,JobGradeId=grade.Id,StatusId=status==null?null:statuses[status],IsActive=active,DateOfJoining=DateOnly.FromDateTime(now.UtcDateTime.AddMonths(-2)),CreatedAt=now};
        var current=Staff("Current","CONFIRMED");var probation=Staff("Probation","PROBATION");probation.ProbationEndDate=DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1));
        var notice=Staff("Notice","NOTICE");var missing=Staff("Missing",null);var resigned=Staff("Resigned","RESIGNED",false);
        var terminated=Staff("Terminated","TERMINATED");var inactive=Staff("Inactive",null,false);
        var foreign=Staff("Foreign","CONFIRMED",true,foreignCompany.Id);var deleted=Staff("Deleted","CONFIRMED");deleted.DeletedAt=now;
        db.AddRange(current,probation,notice,missing,resigned,terminated,inactive,foreign,deleted);await db.SaveChangesAsync();
        UserAccount Login(Employee e,string suffix,bool active=true,bool deletedLogin=false,bool locked=false)=>new(){EmployeeId=e.Id,Email=key+suffix+"@example.invalid",PasswordHash="Unused-fictional-hash",IsActive=active,DeletedAt=deletedLogin?now:null,LockedAt=locked?now:null,CreatedAt=now,UpdatedAt=now};
        db.AddRange(Login(current,"Deleted",deletedLogin:true),Login(probation,"Active"),Login(probation,"OlderDisabled",false),Login(notice,"Disabled",false),Login(inactive,"Locked",locked:true));
        db.Add(new EmployeeSalaryHistory{EmployeeId=current.Id,BasicSalary=1234,EffectiveFrom=DateOnly.FromDateTime(now.UtcDateTime.AddMonths(-1)),CreatedAt=now});
        await db.SaveChangesAsync();return new(company,current,probation,notice,missing,resigned,terminated,inactive,foreign,deleted);
    }

    private IQueryable<Employee> Scope(HrmsDbContext db,Scenario s)=>db.Employees.AsNoTracking().Where(e=>e.CompanyId==s.Company.Id&&e.DeletedAt==null);

    [Fact]
    public async Task Current_and_former_partition_all_staff_without_using_login_or_losing_notice()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var all=Scope(db,s);
        var current=await EmployeeDirectoryFilters.ApplyView(all,"current").Select(e=>e.Id).ToArrayAsync();
        var former=await EmployeeDirectoryFilters.ApplyView(all,"former").Select(e=>e.Id).ToArrayAsync();
        Assert.Equal(new[]{s.Current.Id,s.Probation.Id,s.Notice.Id,s.MissingStatus.Id}.OrderBy(x=>x),current.OrderBy(x=>x));
        Assert.Equal(new[]{s.Resigned.Id,s.Terminated.Id,s.Inactive.Id}.OrderBy(x=>x),former.OrderBy(x=>x));
        Assert.Empty(current.Intersect(former));Assert.Equal(7,await EmployeeDirectoryFilters.ApplyView(all,"all").CountAsync());
        Assert.DoesNotContain(s.Deleted.Id,current.Concat(former));Assert.DoesNotContain(s.Foreign.Id,current.Concat(former));
    }

    [Fact]
    public async Task Login_filters_separate_archived_accounts_and_match_preferred_account_state()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var all=Scope(db,s);
        var with=await EmployeeDirectoryFilters.ApplyLogin(all,db.Users,"with-account").Select(e=>e.Id).ToArrayAsync();
        var without=await EmployeeDirectoryFilters.ApplyLogin(all,db.Users,"no-account").Select(e=>e.Id).ToArrayAsync();
        var disabled=await EmployeeDirectoryFilters.ApplyLogin(all,db.Users,"disabled").Select(e=>e.Id).ToArrayAsync();
        Assert.Equal(new[]{s.Probation.Id,s.Notice.Id,s.Inactive.Id}.OrderBy(x=>x),with.OrderBy(x=>x));
        Assert.DoesNotContain(s.Current.Id,without);Assert.Equal(3,without.Length);Assert.Empty(with.Intersect(without));
        Assert.Equal(new[]{s.Current.Id},await EmployeeDirectoryFilters.ApplyLogin(all,db.Users,"archived").Select(e=>e.Id).ToArrayAsync());
        Assert.Equal(new[]{s.Notice.Id,s.Inactive.Id}.OrderBy(x=>x),disabled.OrderBy(x=>x));
        Assert.DoesNotContain(s.Probation.Id,disabled); // Its secondary disabled account must not label the preferred active account disabled.
    }

    [Fact]
    public async Task Page_defaults_to_current_and_combines_login_filter_without_writes_or_cross_company_leaks()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var counts=(await db.Users.CountAsync(),await db.Employees.CountAsync(),await db.Set<EmployeeSalaryHistory>().CountAsync(),await db.AuditLogs.CountAsync());
        var page=Page(db,s);page.LoginAccess="no-account";
        Assert.IsType<PageResult>(await page.OnGetAsync("hr-manager","company",null,null,default));
        Assert.Equal("current",page.DirectoryView);Assert.Equal(7,page.TotalEmployees);Assert.Equal(4,page.CurrentEmployeeCount);Assert.Equal(3,page.FormerEmployeeCount);
        Assert.Equal(new[]{s.MissingStatus.Id},page.Employees.Select(e=>e.Id));
        Assert.All(page.Employees,e=>Assert.Equal("Not enabled",e.LoginAccessLabel));
        Assert.Equal(counts,(await db.Users.CountAsync(),await db.Employees.CountAsync(),await db.Set<EmployeeSalaryHistory>().CountAsync(),await db.AuditLogs.CountAsync()));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Former_profile_still_opens_from_default_current_view_and_filters_survive_return_navigation()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var page=Page(db,s);
        Assert.IsType<PageResult>(await page.OnGetAsync("hr-manager","company","details",s.Resigned.Id,default));
        Assert.Equal(s.Resigned.Id,page.SelectedEmployee!.Id);
        page.DirectoryView="former";page.LoginAccess="with-account";page.Search="Directory";page.ConfirmationDue=true;page.PageNumber=3;
        var route=page.DirectoryRoutes();Assert.Equal("former",route["DirectoryView"]);Assert.Equal("with-account",route["LoginAccess"]);Assert.Equal("true",route["ConfirmationDue"]);Assert.Equal("3",route["PageNumber"]);
        Assert.Equal("1",page.DirectoryRoutes("all",1)["PageNumber"]);Assert.Equal("all",page.DirectoryRoutes("all",1)["Status"]);
        Assert.IsType<NotFoundResult>(await Page(db,s).OnGetAsync("hr-manager","company","details",s.Foreign.Id,default));
        Assert.IsType<NotFoundResult>(await Page(db,s).OnGetAsync("hr-manager","company","details",s.Deleted.Id,default));
    }

    [Fact]
    public async Task Legacy_activity_links_remain_usable_and_invalid_filters_do_not_expand_scope()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var legacy=Page(db,s);legacy.Status="inactive";
        Assert.IsType<PageResult>(await legacy.OnGetAsync("hr-manager","company",null,null,default));
        Assert.Equal("all",legacy.DirectoryView);Assert.Equal(2,legacy.FilteredCount);Assert.All(legacy.Employees,e=>Assert.False(e.IsActive));
        var invalid=Page(db,s);invalid.DirectoryView="bypass";invalid.LoginAccess="include-other-companies";
        Assert.IsType<PageResult>(await invalid.OnGetAsync("hr-manager","company",null,null,default));
        Assert.Equal("current",invalid.DirectoryView);Assert.Equal("all",invalid.LoginAccess);Assert.Equal(4,invalid.FilteredCount);
    }

    [Fact]
    public async Task Confirmation_filter_and_export_share_directory_and_login_scope_and_keep_export_authorization()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var due=Page(db,s);due.ConfirmationDue=true;due.LoginAccess="with-account";
        Assert.IsType<PageResult>(await due.OnGetAsync("hr-manager","company",null,null,default));Assert.Equal(s.Probation.Id,Assert.Single(due.Employees).Id);
        var export=Page(db,s);export.DirectoryView="former";export.LoginAccess="with-account";
        var file=Assert.IsType<FileContentResult>(await export.OnGetExportPdfAsync("hr-manager","company",default));
        Assert.Equal("application/pdf",file.ContentType);Assert.True(file.FileContents.Length>100);
        Assert.IsType<ForbidResult>(await Page(db,s,export:false).OnGetExportPdfAsync("hr-manager","company",default));
        var denied=Page(db,s,view:false);Assert.IsType<ForbidResult>(await denied.OnGetAsync("hr-manager","company",null,null,default));
    }

    [Fact]
    public async Task Pagination_and_team_scope_apply_the_same_filters()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        s.Probation.SuperiorId=s.Current.Id;s.Notice.SuperiorId=s.Current.Id;await db.SaveChangesAsync();
        var team=Page(db,s);team.LoginAccess="disabled";
        Assert.IsType<PageResult>(await team.OnGetAsync("hr-manager","team",null,null,default));Assert.Equal(2,team.TotalEmployees);Assert.Equal(s.Notice.Id,Assert.Single(team.Employees).Id);
        var first=Page(db,s);await first.OnGetAsync("hr-manager","company",null,null,default);
        for(var n=0;n<first.RuntimeParameters.DefaultPageSize;n++)db.Add(new Employee{CompanyId=s.Company.Id,EmployeeNo=Guid.NewGuid().ToString("N"),FullName="Paged fictional "+n,BranchId=s.Current.BranchId,DepartmentId=s.Current.DepartmentId,PositionId=s.Current.PositionId,JobGradeId=s.Current.JobGradeId,IsActive=true,CreatedAt=DateTimeOffset.UtcNow});
        await db.SaveChangesAsync();var page=Page(db,s);page.PageNumber=2;page.LoginAccess="no-account";
        await page.OnGetAsync("hr-manager","company",null,null,default);Assert.Equal(2,page.PageNumber);Assert.NotEmpty(page.Employees);Assert.True(page.TotalPages>=2);
        Assert.Equal("no-account",page.DirectoryRoutes(pageNumber:1)["LoginAccess"]);
    }

    [Fact]
    public async Task My_team_excludes_indirect_unrelated_cross_company_and_deleted_reports_everywhere()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        s.Probation.SuperiorId=s.Current.Id;
        s.Notice.SuperiorId=s.Probation.Id; // Indirect report must not appear in My Team.
        s.Foreign.SuperiorId=s.Current.Id;
        s.Deleted.SuperiorId=s.Current.Id;
        await db.SaveChangesAsync();
        var team=Page(db,s);team.DirectoryView="all";
        Assert.IsType<PageResult>(await team.OnGetAsync("hr-manager","team",null,null,default));
        Assert.Equal(s.Probation.Id,Assert.Single(team.Employees).Id);Assert.Equal(1,team.TotalEmployees);
        Assert.False(team.CanEdit);Assert.False(team.CanManageLoginAccounts);Assert.False(team.CanViewSensitive);
        foreach(var id in new[]{s.Notice.Id,s.MissingStatus.Id,s.Foreign.Id,s.Deleted.Id,s.Current.Id})
            Assert.IsType<NotFoundResult>(await Page(db,s).OnGetAsync("hr-manager","team","details",id,default));
        var export=Page(db,s);export.Search=s.Notice.FullName;export.DirectoryView="all";
        Assert.IsType<FileContentResult>(await export.OnGetExportPdfAsync("hr-manager","team",default));
        // Removing a reporting link immediately removes directory access on the next request.
        s.Probation.SuperiorId=null;await db.SaveChangesAsync();
        var removed=Page(db,s);await removed.OnGetAsync("hr-manager","team",null,null,default);
        Assert.Empty(removed.Employees);Assert.Equal(0,removed.TotalEmployees);
    }

    [Fact]
    public async Task Reporting_page_preserves_company_scope_and_resolves_manager_from_live_account()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        s.Notice.SuperiorId=s.Probation.Id;await db.SaveChangesAsync();
        ReportingStructureModel Reporting(bool allowed=true)=>new(db,new Navigation(allowed,false)){PageContext=Page(db,s).PageContext};
        var company=Reporting();Assert.IsType<PageResult>(await company.OnGetAsync("hr-manager","company",default));
        Assert.Contains(company.Rows,r=>r.Person.Id==s.Current.Id);Assert.DoesNotContain(company.Rows,r=>r.Person.Id==s.Foreign.Id||r.Person.Id==s.Deleted.Id);
        Assert.Contains(company.Rows,r=>r.Person.Id==s.MissingStatus.Id); // No login is needed to appear.
        Assert.IsType<ForbidResult>(await Reporting(false).OnGetAsync("hr-manager","company",default));
        var team=Reporting();
        var login=await db.Users.SingleAsync(u=>u.EmployeeId==s.Probation.Id&&u.IsActive&&u.DeletedAt==null);
        var claims=(ClaimsIdentity)team.User.Identity!;
        claims.RemoveClaim(claims.FindFirst(ClaimTypes.NameIdentifier)!);claims.AddClaim(new(ClaimTypes.NameIdentifier,login.Id.ToString()));
        // The employee_id claim still points to Current; the live login must take precedence.
        Assert.IsType<PageResult>(await team.OnGetAsync("hr-manager","team",default));
        Assert.Equal(new[]{s.Probation.Id,s.Notice.Id}.OrderBy(x=>x),team.Rows.Select(r=>r.Person.Id).OrderBy(x=>x));
        Assert.DoesNotContain(team.Rows,r=>r.Person.Id==s.Current.Id);
        var search=Reporting();search.Search=s.Foreign.FullName;
        await search.OnGetAsync("hr-manager","company",default);Assert.Empty(search.Rows);
    }

    [Fact]
    public async Task Lifecycle_supervisor_groups_are_grouped_by_position_and_exclude_self_and_subordinates()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        var key=Guid.NewGuid().ToString("N")[..8];var now=DateTimeOffset.UtcNow;
        var ceoGrade=new JobGrade{GradeCode="SM"+key,GradeName="Senior Management",GradeLevel=10,IsActive=true,CreatedAt=now};
        var mgrGrade=new JobGrade{GradeCode="M2"+key,GradeName="Manager",GradeLevel=5,IsActive=true,CreatedAt=now};
        var execGrade=new JobGrade{GradeCode="E3"+key,GradeName="Executive",GradeLevel=2,IsActive=true,CreatedAt=now};
        db.AddRange(ceoGrade,mgrGrade,execGrade);await db.SaveChangesAsync();

        var deptId=s.Current.DepartmentId;var branchId=s.Current.BranchId;
        var ceoPos=new Position{CompanyId=s.Company.Id,DepartmentId=deptId,JobGradeId=ceoGrade.Id,PositionCode="CEO"+key,PositionTitle="Chief Executive Officer",IsActive=true,CreatedAt=now};
        var mgrPos=new Position{CompanyId=s.Company.Id,DepartmentId=deptId,JobGradeId=mgrGrade.Id,PositionCode="MGR"+key,PositionTitle="Finance Manager",IsActive=true,CreatedAt=now};
        var execPos=new Position{CompanyId=s.Company.Id,DepartmentId=deptId,JobGradeId=execGrade.Id,PositionCode="EXC"+key,PositionTitle="Finance Executive",IsActive=true,CreatedAt=now};
        db.AddRange(ceoPos,mgrPos,execPos);await db.SaveChangesAsync();

        // Assign distinct positions/grades and build a 3-level chain: Current (CEO, leader) -> Probation (Manager) -> Notice (Executive), plus MissingStatus (Manager peer)
        s.Current.PositionId=ceoPos.Id;s.Current.JobGradeId=ceoGrade.Id;s.Current.SuperiorId=null;
        s.Probation.PositionId=mgrPos.Id;s.Probation.JobGradeId=mgrGrade.Id;s.Probation.SuperiorId=s.Current.Id;
        s.Notice.PositionId=execPos.Id;s.Notice.JobGradeId=execGrade.Id;s.Notice.SuperiorId=s.Probation.Id;
        s.MissingStatus.PositionId=mgrPos.Id;s.MissingStatus.JobGradeId=mgrGrade.Id;s.MissingStatus.SuperiorId=s.Current.Id;
        // Inactive/terminated/foreign/deleted must also not appear.
        s.Terminated.PositionId=ceoPos.Id;s.Terminated.JobGradeId=ceoGrade.Id;s.Terminated.IsActive=false;
        await db.SaveChangesAsync();

        var module=await db.Modules.SingleOrDefaultAsync(m=>m.RouteSlug==RetiredModuleSlugs.EmploymentManagementSlug&&m.DeletedAt==null);
        if(module==null)
        {
            module=new Module{ModuleCode="EMPLOYMENT_MANAGEMENT",ModuleName="Employment Management",RouteSlug=RetiredModuleSlugs.EmploymentManagementSlug,WorkspaceScope="COMPANY",DataScope="COMPANY",SupportsEdit=true,IsActive=true,CreatedAt=now};
            db.Add(module);await db.SaveChangesAsync();
        }
        else if(module.DataScope!="COMPANY")
        {
            module.DataScope="COMPANY";await db.SaveChangesAsync();
        }

        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"987654"),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(CompanyClaims.CompanyId,s.Company.Id.ToString()),new Claim("employee_id",s.Current.Id.ToString())],"Test"))}};
        var company=new CurrentCompanyContext(http);var audit=new HrmsAuditWriter(db,http);var parameters=new SystemParameterService(db,company);var time=new CompanyTimeService(db,company);
        var nav=new LifecycleNavigation(module.Id);
        var lifecycle=new EmployeeLifecycleService(db,audit,http,company,parameters,time);
        var model=new EmployeeLifecycleModel(db,lifecycle,nav){PageContext=new PageContext{HttpContext=http.HttpContext},Action="assignment"};

        Assert.IsType<PageResult>(await model.OnGetAsync("hr-manager",s.Probation.Id,default));
        Assert.True(model.HasOtherCompanyLeader);
        Assert.Equal(10,model.CurrentLeaderGradeLevel);

        var ids=model.SupervisorGroups.SelectMany(g=>g.Supervisors).Select(x=>x.Id).ToList();
        Assert.Contains(s.Current.Id,ids); // CEO leader
        Assert.Contains(s.MissingStatus.Id,ids); // Peer manager
        Assert.DoesNotContain(s.Probation.Id,ids); // Self excluded
        Assert.DoesNotContain(s.Notice.Id,ids); // Direct subordinate excluded
        Assert.DoesNotContain(s.Terminated.Id,ids);
        Assert.DoesNotContain(s.Foreign.Id,ids);

        // Groups are ordered highest grade level first: CEO (10) before Finance Manager (5)
        Assert.True(model.SupervisorGroups.Count>=2);
        Assert.Equal(ceoPos.Id,model.SupervisorGroups[0].PositionId);
        Assert.Equal("Chief Executive Officer",model.SupervisorGroups[0].PositionTitle);
        Assert.Equal("Senior Management",model.SupervisorGroups[0].GradeName);
    }

    private sealed class LifecycleNavigation(long moduleId):INavigationPermissionService
    {
        public bool IsDatabaseDriven=>true;public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default)=>Task.FromResult<ModuleAccess?>(slug==RetiredModuleSlugs.EmploymentManagementSlug?new(moduleId,"EMPLOYMENT_MANAGEMENT","Employee Management",slug,"Employment Management",true,true,true,false,false,false,"COMPANY"):null);
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
    }

    private static EmployeeListModel Page(HrmsDbContext db,Scenario s,bool export=true,bool view=true)
    {
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"987654"),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(CompanyClaims.CompanyId,s.Company.Id.ToString()),new Claim("employee_id",s.Current.Id.ToString())},"Test"))}};
        var company=new CurrentCompanyContext(http);var audit=new HrmsAuditWriter(db,http);var parameters=new SystemParameterService(db,company);var time=new CompanyTimeService(db,company);var nav=new Navigation(view,export);
        return new EmployeeListModel(db,new RoleDashboardCatalog(),nav,parameters,audit,new EmployeeLifecycleService(db,audit,http,company,parameters,time),new AddEmployeeAccessService(nav),new AccountAdministrationService(db,nav,company,time,audit),PersonalDataProtector.CreateForStandaloneVerifier(new EphemeralDataProtectionProvider(),new TestEnvironment()),null,new ShiftAssignmentService(db,audit))
            {PageContext=new PageContext{HttpContext=http.HttpContext}};
    }
    private sealed class Navigation(bool view,bool export):INavigationPermissionService
    {
        public bool IsDatabaseDriven=>true;public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default)=>Task.FromResult<ModuleAccess?>(view&&slug is "employee-list" or "team-employee-list"?new(1,"TEST","Directory",slug!,"Employee Management",false,false,false,false,export,false,"COMPANY"):null);
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
    }
    private sealed class TestEnvironment:IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="HRMS.Tests";public string ContentRootPath{get;set;}=Path.GetTempPath();public string WebRootPath{get;set;}=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
    }
}
