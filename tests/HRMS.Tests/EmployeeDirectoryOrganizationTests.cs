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
        ReportingStructureModel Reporting(bool allowed = true)
        {
            var context = Page(db, s).PageContext;
            var http = new HttpContextAccessor { HttpContext = context.HttpContext };
            var company = new CurrentCompanyContext(http);
            var lifecycle = new EmployeeLifecycleService(db, new HrmsAuditWriter(db, http), http, company,
                new SystemParameterService(db, company));
            return new ReportingStructureModel(db, new Navigation(allowed, false), lifecycle) { PageContext = context };
        }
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
        Assert.Equal(10,model.HighestActiveGradeLevel);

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangeAsync_unassigns_only_the_selected_employee_and_rejects_cycles(bool startsToday)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        var key=Guid.NewGuid().ToString("N")[..8];var now=DateTimeOffset.UtcNow;

        var ceoGrade=new JobGrade{GradeCode="SM"+key,GradeName="Senior Management",GradeLevel=10,IsActive=true,CreatedAt=now};
        var mgrGrade=new JobGrade{GradeCode="M2"+key,GradeName="Manager",GradeLevel=5,IsActive=true,CreatedAt=now};
        db.AddRange(ceoGrade,mgrGrade);await db.SaveChangesAsync();
        db.AddRange(
            new CompanyJobGrade{CompanyId=s.Company.Id,JobGradeId=ceoGrade.Id,IsActive=true,CreatedAt=now},
            new CompanyJobGrade{CompanyId=s.Company.Id,JobGradeId=mgrGrade.Id,IsActive=true,CreatedAt=now});

        var reasonType=await db.ReferenceTypes.SingleOrDefaultAsync(t=>t.TypeCode=="EMPLOYEE_CHANGE_REASON");
        if(reasonType==null){reasonType=new ReferenceType{TypeCode="EMPLOYEE_CHANGE_REASON",Name="Change reason",IsActive=true,CreatedAt=now};db.Add(reasonType);await db.SaveChangesAsync();}
        var reason=await db.ReferenceValues.SingleOrDefaultAsync(r=>r.ReferenceTypeId==reasonType.Id&&r.CompanyId==null&&r.IsActive);
        if(reason==null){reason=new ReferenceValue{ReferenceTypeId=reasonType.Id,ValueCode="TRANSFER"+key,ValueName="Transfer",IsActive=true,CreatedAt=now};db.Add(reason);await db.SaveChangesAsync();}

        var deptId=s.Current.DepartmentId;var branchId=s.Current.BranchId;
        var ceoPos=new Position{CompanyId=s.Company.Id,DepartmentId=deptId,JobGradeId=ceoGrade.Id,PositionCode="CEO"+key,PositionTitle="Chief Executive Officer",IsActive=true,CreatedAt=now};
        var mgrPos=new Position{CompanyId=s.Company.Id,DepartmentId=deptId,JobGradeId=mgrGrade.Id,PositionCode="MGR"+key,PositionTitle="Manager",IsActive=true,CreatedAt=now};
        db.AddRange(ceoPos,mgrPos);await db.SaveChangesAsync();

        // Make s.Current the sole active top leader (CEO 10), s.Probation a peer CEO (10) reporting to s.Current, and others Manager (5) reporting to s.Current.
        s.Current.PositionId=ceoPos.Id;s.Current.JobGradeId=ceoGrade.Id;s.Current.SuperiorId=null;
        s.Probation.PositionId=ceoPos.Id;s.Probation.JobGradeId=ceoGrade.Id;s.Probation.SuperiorId=s.Current.Id;
        s.Notice.PositionId=mgrPos.Id;s.Notice.JobGradeId=mgrGrade.Id;s.Notice.SuperiorId=s.Current.Id;
        s.MissingStatus.PositionId=mgrPos.Id;s.MissingStatus.JobGradeId=mgrGrade.Id;s.MissingStatus.SuperiorId=s.Current.Id;
        s.Terminated.IsActive=false;
        db.AddRange(
            new EmployeeAssignmentHistory{EmployeeId=s.Current.Id,CompanyId=s.Company.Id,BranchId=branchId,DepartmentId=deptId,PositionId=ceoPos.Id,JobGradeId=ceoGrade.Id,SuperiorId=null,EffectiveFrom=s.Current.DateOfJoining,CreatedAt=now},
            new EmployeeAssignmentHistory{EmployeeId=s.Probation.Id,CompanyId=s.Company.Id,BranchId=branchId,DepartmentId=deptId,PositionId=ceoPos.Id,JobGradeId=ceoGrade.Id,SuperiorId=s.Current.Id,EffectiveFrom=s.Probation.DateOfJoining,CreatedAt=now});
        await db.SaveChangesAsync();

        var module=await db.Modules.SingleOrDefaultAsync(m=>m.RouteSlug==RetiredModuleSlugs.EmploymentManagementSlug&&m.DeletedAt==null);
        if(module==null){module=new Module{ModuleCode="EMPLOYMENT_MANAGEMENT",ModuleName="Employment Management",RouteSlug=RetiredModuleSlugs.EmploymentManagementSlug,WorkspaceScope="COMPANY",DataScope="COMPANY",SupportsEdit=true,IsActive=true,CreatedAt=now};db.Add(module);await db.SaveChangesAsync();}
        else if(module.DataScope!="COMPANY"){module.DataScope="COMPANY";await db.SaveChangesAsync();}

        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"987654"),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(CompanyClaims.CompanyId,s.Company.Id.ToString()),new Claim("employee_id",s.Current.Id.ToString())],"Test"))}};
        var company=new CurrentCompanyContext(http);var audit=new HrmsAuditWriter(db,http);var parameters=new SystemParameterService(db,company);var time=new AssignmentTestClock(await new CompanyTimeService(db,company).GetTodayAsync(default));
        var today=await time.GetTodayAsync(default);
        if (startsToday)
        {
            var assignment = await db.EmployeeAssignmentHistories.SingleAsync(h => h.EmployeeId == s.Probation.Id);
            assignment.EffectiveFrom = today;
            await db.SaveChangesAsync();
        }
        var lifecycle=new EmployeeLifecycleService(db,audit,http,company,parameters,time);
        var model=new EmployeeLifecycleModel(db,lifecycle,new LifecycleNavigation(module.Id)){PageContext=new PageContext{HttpContext=http.HttpContext},Action="assignment"};

        Assert.IsType<PageResult>(await model.OnGetAsync("hr-manager",s.Current.Id,default));
        var rootCandidates=model.SupervisorGroups.SelectMany(g=>g.Supervisors).Select(x=>x.Id).ToList();
        Assert.DoesNotContain(s.Probation.Id,rootCandidates);
        Assert.DoesNotContain(s.Notice.Id,rootCandidates);

        var current = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Current.Id);
        var cycle = await Assert.ThrowsAsync<EmployeeRuleException>(() => lifecycle.ChangeAsync(new LifecycleInput
        {
            EmployeeId = current.Id, RowVersion = Convert.ToBase64String(current.RowVersion),
            BranchId = branchId, PositionId = ceoPos.Id, SuperiorId = s.Probation.Id,
            EffectiveDate = today, ReasonId = reason.Id, AcknowledgeWarning = true
        }, default));
        Assert.Contains("reporting cycle", cycle.Message);

        // Changing a supervisor's position must not leave existing reports under an incompatible position.
        (await db.Positions.SingleAsync(position => position.Id == mgrPos.Id)).ReportsToPositionId = ceoPos.Id;
        (await db.Employees.SingleAsync(employee => employee.Id == s.MissingStatus.Id)).SuperiorId = s.Probation.Id;
        await db.SaveChangesAsync();
        var managerBeforeChange = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Probation.Id);
        var incompatible = await Assert.ThrowsAsync<EmployeeRuleException>(() => lifecycle.ChangeAsync(new LifecycleInput
        {
            EmployeeId = managerBeforeChange.Id, RowVersion = Convert.ToBase64String(managerBeforeChange.RowVersion),
            BranchId = branchId, PositionId = mgrPos.Id, SuperiorId = current.Id, EffectiveDate = today, ReasonId = reason.Id
        }, default));
        Assert.Contains(s.MissingStatus.FullName!, incompatible.Message);
        Assert.Equal(ceoPos.Id, await db.Employees.Where(e => e.Id == managerBeforeChange.Id).Select(e => e.PositionId).SingleAsync());

        var probation = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Probation.Id);
        await lifecycle.ChangeAsync(new LifecycleInput
        {
            EmployeeId = probation.Id, RowVersion = Convert.ToBase64String(probation.RowVersion),
            BranchId = branchId, PositionId = ceoPos.Id, EffectiveDate = today, ReasonId = reason.Id, AcknowledgeWarning = true
        }, default);

        Assert.Null((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == probation.Id)).SuperiorId);
        Assert.Null((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == current.Id)).SuperiorId);
        Assert.Equal(current.Id, (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Notice.Id)).SuperiorId);
        var history = await db.EmployeeAssignmentHistories.AsNoTracking()
            .Where(h => h.EmployeeId == probation.Id).ToListAsync();
        var activeAssignment = Assert.Single(history, h => h.EffectiveTo == null);
        Assert.Null(activeAssignment.SuperiorId);
        Assert.Equal(today, activeAssignment.EffectiveFrom);
        if (startsToday)
            Assert.Single(history);
        else
            Assert.Equal(today.AddDays(-1), Assert.Single(history, h => h.EffectiveTo != null).EffectiveTo);
        var scheduledInput = new LifecycleInput
        {
            EmployeeId = probation.Id, BranchId = branchId, PositionId = ceoPos.Id,
            SuperiorId = current.Id, EffectiveDate = today.AddDays(2), ReasonId = reason.Id, AcknowledgeWarning = true,
            RowVersion = Convert.ToBase64String((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == probation.Id)).RowVersion)
        };
        scheduledInput.EffectiveDate = today.AddDays(-1);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => lifecycle.ChangeAsync(scheduledInput, default));

        scheduledInput.EffectiveDate = today.AddDays(2);
        Assert.True(await lifecycle.ChangeAsync(scheduledInput, default));
        var scheduled = await PendingAsync();
        await lifecycle.ApplyScheduledAssignmentAsync(scheduled, default);
        Assert.Null((await PendingAsync()).CompletedAt);
        Assert.Null((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == probation.Id)).SuperiorId);

        scheduledInput.ScheduledVersion = Convert.ToBase64String(scheduled.RowVersion);
        scheduledInput.EffectiveDate = today.AddDays(3);
        Assert.True(await lifecycle.ChangeAsync(scheduledInput, default));
        var edited = await PendingAsync();
        Assert.Equal(scheduled.Id, edited.Id);
        Assert.Equal(today.AddDays(3), edited.EffectiveDate);
        await lifecycle.CancelScheduleAsync(probation.Id, Convert.ToBase64String(edited.RowVersion), default);
        Assert.False(await db.ScheduledEmployeeAssignments.AnyAsync(x => x.EmployeeId == probation.Id && x.CompletedAt == null));

        scheduledInput.ScheduledVersion = null;
        Assert.True(await lifecycle.ChangeAsync(scheduledInput, default));
        var due = await PendingAsync();
        time.Date = due.EffectiveDate;
        await lifecycle.ApplyScheduledAssignmentAsync(due, default);
        await lifecycle.ApplyScheduledAssignmentAsync(due, default);
        Assert.Equal(current.Id, (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == probation.Id)).SuperiorId);
        Assert.Equal(due.EffectiveDate, (await db.EmployeeAssignmentHistories.AsNoTracking()
            .SingleAsync(h => h.EmployeeId == probation.Id && h.EffectiveTo == null)).EffectiveFrom);
        Assert.False(await db.ScheduledEmployeeAssignments.AnyAsync(x => x.EmployeeId == probation.Id && x.CompletedAt == null));

        scheduledInput.SuperiorId = null;
        scheduledInput.RowVersion = Convert.ToBase64String((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == probation.Id)).RowVersion);
        scheduledInput.EffectiveDate = time.Date.AddDays(1);
        Assert.True(await lifecycle.ChangeAsync(scheduledInput, default));
        due = await PendingAsync();
        await db.Employees.Where(e => e.Id == probation.Id).ExecuteUpdateAsync(update => update.SetProperty(e => e.IsActive, false));
        time.Date = due.EffectiveDate;
        await lifecycle.ApplyScheduledAssignmentAsync(due, default);
        Assert.NotNull((await db.ScheduledEmployeeAssignments.AsNoTracking().SingleAsync(x => x.Id == due.Id)).Failure);
        Assert.True(await db.NotificationEvents.AnyAsync(x => x.EntityType == nameof(ScheduledEmployeeAssignment) && x.EntityId == due.Id));
        Assert.Equal(current.Id, (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == probation.Id)).SuperiorId);

        Task<ScheduledEmployeeAssignment> PendingAsync() => db.ScheduledEmployeeAssignments.AsNoTracking()
            .SingleAsync(x => x.EmployeeId == probation.Id && x.CompletedAt == null);
    }

    private sealed class AssignmentTestClock(DateOnly date) : ICompanyTimeService
    {
        public DateOnly Date { get; set; } = date;
        public Task<DateOnly> GetTodayAsync(CancellationToken ct = default) => Task.FromResult(Date);
        public Task<DateOnly> GetTodayForCompanyAsync(long? companyId, CancellationToken ct = default) => Task.FromResult(Date);
        public Task<TimeZoneInfo> GetTimeZoneAsync(CancellationToken ct = default) => Task.FromResult(TimeZoneInfo.Utc);
        public Task<DateTimeOffset> GetNowAsync(CancellationToken ct = default) => Task.FromResult(new DateTimeOffset(Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Final_exit_clears_responsibilities_and_opens_clearance_for_outstanding_assets(
        bool saveNoticeFirst, bool hasOutstandingAsset)
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var now = DateTimeOffset.UtcNow;
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var company = new CurrentCompanyContext(http);
        var lifecycle = new EmployeeLifecycleService(db, new HrmsAuditWriter(db, http), http, company, new SystemParameterService(db, company));
        var actorId = await db.Users.Where(u => u.EmployeeId == s.Inactive.Id).Select(u => u.Id).SingleAsync();
        using var scope = lifecycle.ScopedContext(s.Company.Id, actorId);
        var today = await lifecycle.TodayAsync();
        async Task<long> Ref(string typeCode, string valueCode)
        {
            var type = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == typeCode);
            if (type is null)
            {
                type = new ReferenceType { TypeCode = typeCode, Name = typeCode, IsActive = true, CreatedAt = now };
                db.Add(type);
                await db.SaveChangesAsync();
            }
            var value = await db.ReferenceValues.SingleOrDefaultAsync(v => v.ReferenceTypeId == type.Id && v.ValueCode == valueCode);
            if (value is null)
            {
                value = new ReferenceValue { ReferenceTypeId = type.Id, ValueCode = valueCode, ValueName = valueCode, IsActive = true, CreatedAt = now };
                db.Add(value);
                await db.SaveChangesAsync();
            }
            return value.Id;
        }

        var typeId = await Ref("EXIT_TYPE", "RESIGNATION");
        var reasonId = await Ref("EXIT_REASON", "PERSONAL");
        var leader = s.Probation;
        s.Current.SuperiorId = leader.Id;
        s.Notice.SuperiorId = s.Current.Id;
        s.MissingStatus.SuperiorId = leader.Id;
        var department = await db.Departments.SingleAsync(d => d.Id == leader.DepartmentId);
        department.IsActive = true;
        department.DepartmentHeadId = leader.Id;
        var site = await db.BranchSites.SingleAsync(b => b.Id == leader.BranchId);
        site.IsActive = true;
        site.SiteManagerId = leader.Id;
        lifecycle.OpenAssignment(leader, leader.DateOfJoining, null, null);
        lifecycle.OpenAssignment(s.Current, s.Current.DateOfJoining, null, null);
        var account = await db.Users.FirstAsync(u => u.EmployeeId == leader.Id && u.IsActive);
        var request = new ApprovalFlowRequest
        {
            CompanyId = s.Company.Id, ProcessCode = ApprovalProcess.Leave, EntityId = leader.Id,
            ApplicantEmployeeId = s.Current.Id, TotalLevels = 3,
            Steps =
            [
                new() { LevelOrder = 1, AssignedUserId = account.Id, Status = ApprovalStatuses.Pending },
                new() { LevelOrder = 2, AssignedUserId = account.Id, Status = ApprovalStatuses.Waiting },
                new() { LevelOrder = 3, AssignedUserId = account.Id, Status = ApprovalStatuses.Approved }
            ]
        };
        db.Add(request);
        await db.SaveChangesAsync();
        var asset = new CompanyAsset
        {
            CompanyId = s.Company.Id, Code = $"EXIT-{leader.Id}", Name = "Laptop for exit test",
            Status = hasOutstandingAsset ? "ASSIGNED" : "AVAILABLE", CreatedBy = actorId, CreatedAt = now
        };
        db.Add(asset);
        await db.SaveChangesAsync();
        var assignment = new AssetAssignment
        {
            AssetId = asset.Id, EmployeeId = leader.Id, AssignedDate = today.AddDays(-2),
            AssignedBy = actorId, ReturnDate = hasOutstandingAsset ? null : today
        };
        db.Add(assignment);
        await db.SaveChangesAsync();
        var exit = new LifecycleInput
        {
            EmployeeId = leader.Id, RowVersion = Convert.ToBase64String(leader.RowVersion),
            NoticeDate = today, LastWorkingDate = today, ExitTypeId = typeId, ReasonId = reasonId
        };

        if (saveNoticeFirst)
        {
            await lifecycle.ExitAsync(exit, noticeOnly: true, default);
            Assert.Equal(leader.Id, (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Current.Id)).SuperiorId);
            Assert.Equal(leader.Id, (await db.Departments.AsNoTracking().SingleAsync(d => d.Id == department.Id)).DepartmentHeadId);
            Assert.Equal(account.Id, (await db.ApprovalFlowRequestSteps.AsNoTracking().SingleAsync(x => x.RequestId == request.Id && x.LevelOrder == 1)).AssignedUserId);

            var pending = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == leader.Id);
            exit.RowVersion = Convert.ToBase64String(pending.RowVersion);
            var noticeId = await db.EmployeeExits.Where(row => row.EmployeeId == leader.Id)
                .Select(row => row.Id).SingleAsync();
            Assert.False(await db.Set<AssetExitClearance>().AnyAsync(row => row.EmployeeExitId == noticeId));
        }
        await lifecycle.ExitAsync(exit, noticeOnly: false, default);
        var exitId = await db.EmployeeExits.Where(row => row.EmployeeId == leader.Id)
            .Select(row => row.Id).SingleAsync();
        var cases = await db.Set<AssetExitClearance>().Where(row => row.EmployeeExitId == exitId).ToListAsync();
        if (hasOutstandingAsset)
        {
            var clearance = Assert.Single(cases);
            Assert.Equal("OPEN", clearance.Status);
            Assert.Equal(actorId, clearance.CreatedBy);
            Assert.Equal(s.Company.Id, clearance.CompanyId);
            var item = await db.Set<AssetExitClearanceItem>().SingleAsync(row => row.ClearanceId == clearance.Id);
            Assert.Equal(assignment.Id, item.AssignmentId);
            Assert.Equal("PENDING", item.Resolution);
            Assert.Null((await db.Set<AssetAssignment>().SingleAsync(row => row.Id == assignment.Id)).ReturnDate);
            Assert.Equal("ASSIGNED", (await db.Set<CompanyAsset>().SingleAsync(row => row.Id == asset.Id)).Status);
        }
        else
        {
            Assert.Empty(cases);
        }
        Assert.False((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == leader.Id)).IsActive);
        Assert.Null((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Current.Id)).SuperiorId);
        Assert.Null((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.MissingStatus.Id)).SuperiorId);
        Assert.Equal(s.Current.Id, (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.Notice.Id)).SuperiorId);
        Assert.Null((await db.Departments.AsNoTracking().SingleAsync(d => d.Id == department.Id)).DepartmentHeadId);
        Assert.Null((await db.BranchSites.AsNoTracking().SingleAsync(b => b.Id == site.Id)).SiteManagerId);
        Assert.False((await db.Users.AsNoTracking().SingleAsync(u => u.Id == account.Id)).IsActive);
        Assert.Null((await db.EmployeeAssignmentHistories.AsNoTracking()
            .SingleAsync(h => h.EmployeeId == s.Current.Id && h.EffectiveTo == null)).SuperiorId);
        var steps = await db.ApprovalFlowRequestSteps.AsNoTracking().Where(x => x.RequestId == request.Id)
            .OrderBy(x => x.LevelOrder).ToListAsync();
        Assert.All(steps.Take(2), step =>
        {
            Assert.Null(step.AssignedUserId);
            Assert.True(step.IsFallback);
            Assert.Equal(ApprovalFlowService.FallbackRoleCode, step.RoleCode);
        });
        Assert.Equal(account.Id, steps[2].AssignedUserId);
        Assert.Single(await db.EmployeeExits.AsNoTracking().Where(e => e.EmployeeId == leader.Id && e.CompletedAt != null).ToListAsync());
    }

    [Fact]
    public async Task AddEmployee_uses_onboarding_user_groups_enforces_mandatory_fields_and_preserves_existing_reporting_lines()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        var key=Guid.NewGuid().ToString("N")[..8];var now=DateTimeOffset.UtcNow;

        var ceoGrade=new JobGrade{GradeCode="SM"+key,GradeName="Senior Management",GradeLevel=10,IsActive=true,CreatedAt=now};
        var staffGrade=new JobGrade{GradeCode="S"+key,GradeName="Staff",GradeLevel=3,IsActive=true,CreatedAt=now};
        db.AddRange(ceoGrade,staffGrade);await db.SaveChangesAsync();
        db.AddRange(
            new CompanyJobGrade{CompanyId=s.Company.Id,JobGradeId=ceoGrade.Id,IsActive=true,CreatedAt=now},
            new CompanyJobGrade{CompanyId=s.Company.Id,JobGradeId=staffGrade.Id,IsActive=true,CreatedAt=now});

        async Task<ReferenceValue> EnsureRef(string typeCode,string valueCode,string valueName){
            var rt=await db.ReferenceTypes.SingleOrDefaultAsync(t=>t.TypeCode==typeCode);
            if(rt==null){rt=new ReferenceType{TypeCode=typeCode,Name=typeCode,IsActive=true,CreatedAt=now};db.Add(rt);await db.SaveChangesAsync();}
            var rv=await db.ReferenceValues.SingleOrDefaultAsync(r=>r.ReferenceTypeId==rt.Id&&r.ValueCode==valueCode&&r.CompanyId==null);
            if(rv==null){rv=new ReferenceValue{ReferenceTypeId=rt.Id,ValueCode=valueCode,ValueName=valueName,IsActive=true,CreatedAt=now};db.Add(rv);await db.SaveChangesAsync();}
            return rv;
        }
        var empType=await EnsureRef("EMPLOYMENT_TYPE","PERMANENT","Permanent");
        var confirmed=await EnsureRef("EMPLOYMENT_STATUS","CONFIRMED","Confirmed");
        var salaryType=await EnsureRef("SALARY_TYPE","MONTHLY","Monthly");
        var bankRef=await EnsureRef("BANK","MBB","Maybank");
        var relRef=await EnsureRef("RELATIONSHIP","SPOUSE","Spouse");
        _=(confirmed,salaryType,bankRef);

        var deptId=s.Current.DepartmentId;var branchId=s.Current.BranchId;
        var ceoPos=new Position{CompanyId=s.Company.Id,DepartmentId=deptId,JobGradeId=ceoGrade.Id,PositionCode="CEO"+key,PositionTitle="Chief Executive Officer",IsActive=true,CreatedAt=now};
        db.Add(ceoPos);await db.SaveChangesAsync();

        // Make s.Current the active company top leader (grade 10)
        s.Current.PositionId=ceoPos.Id;s.Current.JobGradeId=ceoGrade.Id;s.Current.SuperiorId=null;
        await db.SaveChangesAsync();

        var assignableGroup=new Role{RoleCode="STAFF_"+key,RoleName="Assignable Staff",IsActive=true,CreatedAt=now};
        var restrictedGroup=new Role{RoleCode="ADMIN_"+key,RoleName="Restricted Admin",IsActive=true,CreatedAt=now};
        db.AddRange(assignableGroup,restrictedGroup);await db.SaveChangesAsync();
        db.RecruitmentRestrictedRoles.Add(new RecruitmentRestrictedRole{CompanyId=s.Company.Id,RoleId=restrictedGroup.Id,CreatedAt=now,CreatedBy=1});

        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_add_emp_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_add_emp_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_add_emp_numbers)');
            """);
        await db.SaveChangesAsync();

        var actorUser=await db.Users.FirstAsync(u=>u.IsActive&&u.DeletedAt==null);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier,actorUser.Id.ToString()),
            new Claim(ClaimTypes.Role,"HR_MANAGER"),
            new Claim(CompanyClaims.CompanyId,s.Company.Id.ToString()),
            new Claim("employee_id",s.Current.Id.ToString())
        ],"Test"))}};
        var company=new CurrentCompanyContext(http);
        var audit=new HrmsAuditWriter(db,http);
        var parameters=new SystemParameterService(db,company);
        var time=new CompanyTimeService(db,company);
        var lifecycle=new EmployeeLifecycleService(db,audit,http,company,parameters,time);
        var protector=PersonalDataProtector.CreateForStandaloneVerifier(new EphemeralDataProtectionProvider(),new FakeHostEnvironment());
        var grants=new UserGroupGrantService(db,new AddEmployeeNav(),http);
        var creation=new EmployeeCreationService(db,lifecycle,audit,protector,parameters,SqlServerFixture.Hasher,grants);

        var today=await time.GetTodayAsync(default);

        // 1. GetRecruitmentAssignableAsync excludes restrictedGroup and includes assignableGroup
        var availableGroups=await grants.GetRecruitmentAssignableAsync(default);
        Assert.Contains(availableGroups,g=>g.Id==assignableGroup.Id);
        Assert.DoesNotContain(availableGroups,g=>g.Id==restrictedGroup.Id);

        var alphaTag = new string(key[..6].Select(c => (char)('A' + (c % 16))).ToArray());
        var nricTail = (Math.Abs(key.GetHashCode()) % 9000 + 1000).ToString("D4");
        EmployeeCreationInput BaseInput(long groupId)=>new()
        {
            Employment=new NewEmployeeEmployment
            {
                FullName="New Top Leader "+alphaTag,BranchId=branchId,PositionId=ceoPos.Id,SuperiorId=null,
                DateOfJoining=today,EmploymentTypeId=empType.Id,StatusId=confirmed.Id,ConfirmationDate=today,BasicSalary=15000m
            },
            Personal=new NewEmployeePersonal{IdentityNumber="900101-10-"+nricTail,DateOfBirth=new DateOnly(1990,1,1)},
            Contact=new NewEmployeeContact{MobileNumber="0123456789",CurrentAddress="10 JalanAmpang, Kuala Lumpur"},
            Bank=new NewEmployeeBank{BankName="Custom Written Bank "+key,AccountHolder="New Top Leader "+alphaTag,AccountNumber="1234567890"},
            EmergencyContacts=[new NewEmployeeEmergencyContact{ContactName="Jane Doe",RelationshipId=relRef.Id,ContactNumber="0198765432"}],
            PrimaryEmergencyContact=0,
            LoginAccount=new NewEmployeeLoginAccount{CreateLogin=true,LoginEmail="leader."+key+"@example.invalid",UserGroupId=groupId}
        };

        // 2. Missing CurrentAddress rejected for Add Employee
        var noAddress=BaseInput(assignableGroup.Id);noAddress.Contact.CurrentAddress=null;
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>creation.CreateAsync(noAddress,default));

        // 3. Missing Bank rejected for Add Employee
        var noBank=BaseInput(assignableGroup.Id);noBank.Bank=new NewEmployeeBank();
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>creation.CreateAsync(noBank,default));

        // 4. Missing EmergencyContact or missing Relationship rejected for Add Employee
        var noEmergency=BaseInput(assignableGroup.Id);noEmergency.EmergencyContacts=[];
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>creation.CreateAsync(noEmergency,default));
        var noRel=BaseInput(assignableGroup.Id);noRel.EmergencyContacts[0].RelationshipId=null;
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>creation.CreateAsync(noRel,default));

        // 5. Restricted user group rejected
        var badGroup=BaseInput(restrictedGroup.Id);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>creation.CreateAsync(badGroup,default));

        // Adding an employee without a supervisor leaves existing reporting lines intact.
        var valid=BaseInput(assignableGroup.Id);
        var created=await creation.CreateAsync(valid,default);
        var newLeader=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==created.EmployeeId);
        var oldLeader=await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==s.Current.Id);
        Assert.Null(newLeader.SuperiorId);
        Assert.Null(oldLeader.SuperiorId);
        var savedBank=await db.EmployeeBankAccounts.AsNoTracking().SingleAsync(b=>b.EmployeeId==created.EmployeeId);
        var createdBankRef=await db.ReferenceValues.AsNoTracking().SingleAsync(r=>r.Id==savedBank.BankNameId);
        Assert.Equal("CUSTOM WRITTEN BANK "+key.ToUpperInvariant(),createdBankRef.ValueName);
    }

    [Fact]
    public async Task Highest_active_tier_only_can_supervise_same_tier_and_lower_tiers_require_strictly_higher_grade()
    {
        await using var db = fixture.NewContext();
        var s = await Seed(db);
        var key = Guid.NewGuid().ToString("N")[..8];
        var now = DateTimeOffset.UtcNow;

        var g8 = new JobGrade { GradeCode = "G8_" + key, GradeName = "Grade 8", GradeLevel = 8, IsActive = true, CreatedAt = now };
        var g7 = new JobGrade { GradeCode = "G7_" + key, GradeName = "Grade 7", GradeLevel = 7, IsActive = true, CreatedAt = now };
        var g5 = new JobGrade { GradeCode = "G5_" + key, GradeName = "Grade 5", GradeLevel = 5, IsActive = true, CreatedAt = now };
        db.AddRange(g8, g7, g5);
        await db.SaveChangesAsync();

        db.AddRange(
            new CompanyJobGrade { CompanyId = s.Company.Id, JobGradeId = g8.Id, IsActive = true, CreatedAt = now },
            new CompanyJobGrade { CompanyId = s.Company.Id, JobGradeId = g7.Id, IsActive = true, CreatedAt = now },
            new CompanyJobGrade { CompanyId = s.Company.Id, JobGradeId = g5.Id, IsActive = true, CreatedAt = now });

        var deptId = s.Current.DepartmentId;
        var branchId = s.Current.BranchId;
        var pos8 = new Position { CompanyId = s.Company.Id, DepartmentId = deptId, JobGradeId = g8.Id, PositionCode = "P8_" + key, PositionTitle = "Executive Director", IsActive = true, CreatedAt = now };
        var pos7 = new Position { CompanyId = s.Company.Id, DepartmentId = deptId, JobGradeId = g7.Id, PositionCode = "P7_" + key, PositionTitle = "General Manager", IsActive = true, CreatedAt = now };
        var pos5 = new Position { CompanyId = s.Company.Id, DepartmentId = deptId, JobGradeId = g5.Id, PositionCode = "P5_" + key, PositionTitle = "Senior Executive", IsActive = true, CreatedAt = now };
        db.AddRange(pos8, pos7, pos5);
        await db.SaveChangesAsync();

        // Active staff are ONLY in Grade 7 and Grade 5 (Grade 8 has NO active people yet -> Grade 7 is highest active tier).
        s.Current.PositionId = pos7.Id; s.Current.JobGradeId = g7.Id; s.Current.SuperiorId = null;
        s.Probation.PositionId = pos5.Id; s.Probation.JobGradeId = g5.Id; s.Probation.SuperiorId = s.Current.Id;
        s.Notice.PositionId = pos5.Id; s.Notice.JobGradeId = g5.Id; s.Notice.SuperiorId = s.Current.Id;
        s.MissingStatus.PositionId = pos5.Id; s.MissingStatus.JobGradeId = g5.Id; s.MissingStatus.SuperiorId = s.Current.Id;
        s.Terminated.PositionId = pos8.Id; s.Terminated.JobGradeId = g8.Id; s.Terminated.IsActive = false; // Inactive Grade 8 must NOT raise the active ceiling
        await db.SaveChangesAsync();

        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "987654"), new Claim(ClaimTypes.Role, "HR_MANAGER"), new Claim(CompanyClaims.CompanyId, s.Company.Id.ToString()), new Claim("employee_id", s.Current.Id.ToString())], "Test")) } };
        var company = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var parameters = new SystemParameterService(db, company);
        var time = new CompanyTimeService(db, company);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, company, parameters, time);

        // 1. With Grade 8 empty, Grade 7 is highest active tier -> Grade 7 CAN supervise Grade 7.
        var okSameTop = await lifecycle.ValidateAssignmentAsync(null, new(branchId, pos7.Id, s.Current.Id), true, default);
        Assert.Equal(pos7.Id, okSameTop.Id);

        // 2. Grade 5 is NOT highest active tier -> Grade 5 CANNOT supervise Grade 5.
        var errSameLower = await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            lifecycle.ValidateAssignmentAsync(null, new(branchId, pos5.Id, s.Probation.Id), true, default));
        Assert.Contains("Only the highest active job grade tier can supervise the same tier", errSameLower.Message);

        // 3. Grade 7 CAN supervise Grade 5 (7 > 5).
        var okHigher = await lifecycle.ValidateAssignmentAsync(null, new(branchId, pos5.Id, s.Current.Id), true, default);
        Assert.Equal(pos5.Id, okHigher.Id);

        // 4. Grade 5 CANNOT supervise Grade 7 (5 < 7).
        var errLower = await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            lifecycle.ValidateAssignmentAsync(null, new(branchId, pos7.Id, s.Probation.Id), true, default));
        Assert.Contains("higher than this position", errLower.Message);

        // 5. Now someone actively joins Grade 8 -> Grade 8 becomes the highest active tier.
        s.MissingStatus.PositionId = pos8.Id; s.MissingStatus.JobGradeId = g8.Id; s.MissingStatus.SuperiorId = null;
        s.Current.SuperiorId = s.MissingStatus.Id;
        await db.SaveChangesAsync();

        // Grade 8 CAN supervise Grade 8.
        var okGrade8Same = await lifecycle.ValidateAssignmentAsync(null, new(branchId, pos8.Id, s.MissingStatus.Id), true, default);
        Assert.Equal(pos8.Id, okGrade8Same.Id);

        // Grade 7 can NO LONGER supervise Grade 7 because Grade 8 now has an active employee.
        var errGrade7Same = await Assert.ThrowsAsync<EmployeeRuleException>(() =>
            lifecycle.ValidateAssignmentAsync(null, new(branchId, pos7.Id, s.Current.Id), true, default));
        Assert.Contains("Only the highest active job grade tier can supervise the same tier", errGrade7Same.Message);

        // Grade 8 CAN supervise Grade 7 (8 > 7).
        var okGrade8Over7 = await lifecycle.ValidateAssignmentAsync(null, new(branchId, pos7.Id, s.MissingStatus.Id), true, default);
        Assert.Equal(pos7.Id, okGrade8Over7.Id);
    }

    private sealed class AddEmployeeNav:INavigationPermissionService
    {
        public bool IsDatabaseDriven=>false;public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default)=>Task.FromResult<ModuleAccess?>(null);
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
    }

    private sealed class FakeHostEnvironment:IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Development";
        public string ApplicationName{get;set;}="HRMS.Tests";
        public string ContentRootPath{get;set;}=Path.GetTempPath();
        public string WebRootPath{get;set;}=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();
        public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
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
    private sealed class Navigation(bool view,bool export, bool includeDirectoryLinks = false, bool edit = false, bool lifecycle = false, bool dashboard = false, bool dashboardSensitive = false):INavigationPermissionService
    {
        public bool IsDatabaseDriven=>true;public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
        {
            var definition = new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER");
            return Task.FromResult(includeDirectoryLinks && definition is not null
                ? definition with { Groups = [new DashboardNavGroup("Directory", "people",
                    [new("Employee List", "employee-list"), new("Team Employee List", "team-employee-list")])] }
                : definition);
        }
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default)=>Task.FromResult<ModuleAccess?>(view && (slug is "employee-list" or "team-employee-list" || lifecycle && slug is RetiredModuleSlugs.EmploymentManagementSlug or RetiredModuleSlugs.EmployeeExitSlug
            || dashboard && slug is "my-leave" or "my-claims" or "my-payslip" or "overtime-claim" or "overtime-approval"
                or "leave-approval" or "claim-approval" or "team-leave" or "company-calendar" or "fiscal-year-setup"
                or "my-tasks" or "team-tasks" or "payroll-records" or RetiredModuleSlugs.EmployeeExitSlug
                or RecruitmentModuleSlugs.Vacancies or RecruitmentModuleSlugs.Candidates) ? new(1,"TEST","Directory",slug!,"Employee Management",dashboard,edit,false,dashboard,export,dashboardSensitive,"COMPANY"):null);
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
    }
    private sealed class TestEnvironment:IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="HRMS.Tests";public string ContentRootPath{get;set;}=Path.GetTempPath();public string WebRootPath{get;set;}=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
    }
}
