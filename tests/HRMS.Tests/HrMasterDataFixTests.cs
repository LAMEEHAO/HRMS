using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class HrMasterDataFixTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class Request : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    private sealed class EmptyTemp : ITempDataProvider { public IDictionary<string,object> LoadTempData(HttpContext c)=>new Dictionary<string,object>(); public void SaveTempData(HttpContext c,IDictionary<string,object> v){} }
    private sealed record Setup(Company Company, BranchSite Branch, Department Department, JobGrade Grade, Position Position, ReferenceValue Category,
        long Actor, Request Http, CurrentCompanyContext Current, NotificationTests.TestNavigation Nav, HrSetupWriteService Writer);

    private async Task<Setup> Seed(HrmsDbContext db)
    {
        var code=Guid.NewGuid().ToString("N")[..10];var now=DateTimeOffset.UtcNow;
        var company=new Company{CompanyCode=code,CompanyName="Fictional master company",IsActive=true,CreatedAt=now};db.Add(company);await db.SaveChangesAsync();
        var branch=new BranchSite{CompanyId=company.Id,SiteCode=code,SiteName="Fictional site",IsActive=true,CreatedAt=now};
        var grade=new JobGrade{GradeCode=code,GradeName="Fictional grade",IsActive=true,CreatedAt=now};db.AddRange(branch,grade);await db.SaveChangesAsync();
        var dept=new Department{CompanyId=company.Id,BranchId=branch.Id,DepartmentCode=code,DepartmentName="Fictional department",IsActive=true,CreatedAt=now};db.Add(dept);
        var type=await db.ReferenceTypes.FirstOrDefaultAsync(t=>t.TypeCode=="EMPLOYMENT_TYPE");if(type==null){type=new(){TypeCode="EMPLOYMENT_TYPE",Name="Employment type",IsActive=true};db.Add(type);}await db.SaveChangesAsync();
        var category=new ReferenceValue{ReferenceTypeId=type.Id,ValueCode=code,ValueName="Fictional full-time",IsActive=true,CreatedAt=now};db.Add(category);db.Add(new CompanyJobGrade{CompanyId=company.Id,JobGradeId=grade.Id,IsActive=true});await db.SaveChangesAsync();
        var position=new Position{CompanyId=company.Id,DepartmentId=dept.Id,JobGradeId=grade.Id,EmploymentCategoryId=category.Id,PositionCode=code,PositionTitle="Fictional position",IsActive=true,CreatedAt=now};db.Add(position);await db.SaveChangesAsync();
        var actor=await fixture.AddUserAsync(code+"@example.invalid");db.Add(new UserCompanyAccess{UserId=actor,CompanyId=company.Id});await db.SaveChangesAsync();
        var http=new Request{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,actor.ToString()),new Claim(ClaimTypes.Role,"HR_MANAGER"),new Claim(CompanyClaims.CompanyId,company.Id.ToString())},"fixture"))}};
        var current=new CurrentCompanyContext(http);return new(company,branch,dept,grade,position,category,actor,http,current,new(),new(db,new HrmsAuditWriter(db,http),current));
    }
    private static T Page<T>(T page,Setup s) where T:PageModel {page.PageContext=new PageContext{HttpContext=s.Http.HttpContext!};page.TempData=new TempDataDictionary(s.Http.HttpContext!,new EmptyTemp());return page;}
    private static PositionModel Position(HrmsDbContext db,Setup s)=>Page(new PositionModel(db,new RoleDashboardCatalog(),new RoleDashboardResolver(new RoleDashboardCatalog()),s.Nav,new PositionSchemaService(db),new SystemParameterService(db,s.Current),s.Writer),s);
    private static JobGradeModel Grade(HrmsDbContext db,Setup s)=>Page(new JobGradeModel(db,new RoleDashboardCatalog(),new RoleDashboardResolver(new RoleDashboardCatalog()),s.Nav,new JobGradeSchemaService(db),new SystemParameterService(db,s.Current),s.Writer),s);
    private static string Version(byte[] value)=>Convert.ToBase64String(value);

    [Fact]
    public async Task Real_add_handlers_use_store_generated_keys_and_write_one_attributed_event_without_seeding_settings()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var catalog=new RoleDashboardCatalog();var resolver=new RoleDashboardResolver(catalog);var parameters=new SystemParameterService(db,s.Current);var time=new CompanyTimeService(db,s.Current);
        var settings=await db.SystemSettings.CountAsync();var prefix=Guid.NewGuid().ToString("N")[..8];
        var branch=Page(new BranchSiteModel(db,catalog,resolver,s.Nav,new BranchSiteSchemaService(db),parameters,s.Writer,time),s);
        branch.Input=new(){CompanyId=s.Company.Id,SiteCode=prefix,SiteName="New fictional site",SiteType="Office",IsActive=true};
        Assert.IsType<RedirectToPageResult>(await branch.OnPostSaveAsync("hr-manager",default));Assert.Null(branch.ErrorMessage);
        var savedBranch=await db.BranchSites.SingleAsync(b=>b.SiteCode==prefix);Assert.True(savedBranch.Id>0);
        var dept=Page(new DepartmentModel(db,catalog,resolver,s.Nav,new DepartmentSchemaService(db),parameters,s.Writer,time),s);
        dept.Input=new(){CompanyId=s.Company.Id,BranchId=savedBranch.Id,DepartmentCode=prefix,DepartmentName="New fictional department",IsActive=true};
        Assert.IsType<RedirectToPageResult>(await dept.OnPostSaveAsync("hr-manager",default));Assert.Null(dept.ErrorMessage);
        var savedDept=await db.Departments.SingleAsync(d=>d.DepartmentCode==prefix);Assert.True(savedDept.Id>0);
        var position=Position(db,s);position.Input=new(){DepartmentId=savedDept.Id,JobGradeId=s.Grade.Id,EmploymentCategoryId=s.Category.Id,PositionCode=prefix,PositionTitle="New fictional position",IsActive=true};
        Assert.IsType<RedirectToPageResult>(await position.OnPostSaveAsync("hr-manager",default));Assert.Null(position.ErrorMessage);
        var savedPosition=await db.Positions.SingleAsync(p=>p.PositionCode==prefix);Assert.True(savedPosition.Id>0);
        var grade=Grade(db,s);grade.Input=new(){GradeCode=prefix,GradeName="New fictional grade",GradeLevel=9,IsActive=true};
        Assert.IsType<RedirectToPageResult>(await grade.OnPostSaveAsync("hr-manager",default));Assert.Null(grade.ErrorMessage);
        var savedGrade=await db.JobGrades.SingleAsync(g=>g.GradeCode==prefix);
        var reference=Page(new HrReferenceDataModel(db,catalog,resolver,s.Nav,new ReferenceDataSchemaService(db),parameters,s.Writer),s);
        reference.Input=new(){ReferenceTypeId=s.Category.ReferenceTypeId,ReferenceCode=prefix,ReferenceValue="New fictional reference",DisplayOrder=5,IsActive=true};
        Assert.IsType<RedirectToPageResult>(await reference.OnPostSaveAsync("hr-manager",default));Assert.Null(reference.ErrorMessage);
        var savedReference=await db.ReferenceValues.SingleAsync(v=>v.ValueCode==prefix.ToUpperInvariant());
        foreach(var pair in new[]{("BranchSite",savedBranch.Id),("Department",savedDept.Id),("Position",savedPosition.Id)}){
            var log=await db.AuditLogs.SingleAsync(a=>a.EntityType==pair.Item1&&a.EntityId==pair.Item2);Assert.Equal(s.Actor,log.UserId);Assert.Equal(s.Company.Id,log.CompanyId);Assert.Contains("changes",log.MetadataJson);
        }
        foreach(var pair in new[]{("JobGrade",savedGrade.Id),("ReferenceValue",savedReference.Id)}){
            var log=await db.AuditLogs.SingleAsync(a=>a.EntityType==pair.Item1&&a.EntityId==pair.Item2);Assert.Equal(s.Actor,log.UserId);Assert.Equal(s.Company.Id,log.CompanyId);Assert.Contains("changes",log.MetadataJson);
        }
        Assert.Single(await db.AuditLogs.Where(a=>a.EntityType=="CompanyJobGrade"&&a.CompanyId==s.Company.Id).ToListAsync());
        Assert.Equal(settings,await db.SystemSettings.CountAsync());
        s.Nav.Allowed=false;Assert.IsType<ForbidResult>(await position.OnPostSaveAsync("hr-manager",default));
    }

    [Fact]
    public async Task Occupied_position_and_company_grade_cannot_be_disabled_or_reassigned_and_failed_changes_leave_no_audit()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var employee=new Employee{CompanyId=s.Company.Id,BranchId=s.Branch.Id,DepartmentId=s.Department.Id,PositionId=s.Position.Id,JobGradeId=s.Grade.Id,FullName="Fictional assigned staff",IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(employee);await db.SaveChangesAsync();
        var events=await db.AuditLogs.CountAsync();var p=Position(db,s);
        Assert.IsType<RedirectToPageResult>(await p.OnPostToggleStatusAsync("hr-manager",s.Position.Id,Version(s.Position.RowVersion),default));Assert.Contains("active employee",p.ErrorMessage);
        Assert.True(await db.Positions.Where(x=>x.Id==s.Position.Id).Select(x=>x.IsActive).SingleAsync());
        var grade=Grade(db,s);Assert.IsType<RedirectToPageResult>(await grade.OnPostToggleStatusAsync("hr-manager",s.Grade.Id,Version(s.Grade.RowVersion),default));Assert.Contains("active employee",grade.ErrorMessage);
        Assert.True(await db.CompanyJobGrades.Where(g=>g.CompanyId==s.Company.Id&&g.JobGradeId==s.Grade.Id).Select(g=>g.IsActive).SingleAsync());
        var other=new Department{CompanyId=s.Company.Id,BranchId=s.Branch.Id,DepartmentCode=Guid.NewGuid().ToString("N"),DepartmentName="Another fictional department",IsActive=true};db.Add(other);await db.SaveChangesAsync();
        var saved=await db.Positions.AsNoTracking().SingleAsync(x=>x.Id==s.Position.Id);p=Position(db,s);p.Input=PositionModel.PositionInput.From(saved);p.Input.DepartmentId=other.Id;
        await p.OnPostSaveAsync("hr-manager",default);Assert.Contains("active employee",p.ErrorMessage);Assert.Equal(s.Department.Id,await db.Positions.Where(x=>x.Id==saved.Id).Select(x=>x.DepartmentId).SingleAsync());
        Assert.Equal(events,await db.AuditLogs.CountAsync());Assert.Equal(s.Position.Id,await db.Employees.Where(e=>e.Id==employee.Id).Select(e=>e.PositionId).SingleAsync());
    }

    [Fact]
    public async Task Tokens_are_required_and_stale_or_view_only_posts_do_not_change_records()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var events=await db.AuditLogs.CountAsync();
        foreach(var token in new string?[]{null,"","not-base64",Version(new byte[1]),Version(new byte[8])}){
            var p=Position(db,s);await p.OnPostToggleStatusAsync("hr-manager",s.Position.Id,token,default);Assert.NotNull(p.ErrorMessage);db.ChangeTracker.Clear();
            Assert.True(await db.Positions.Where(x=>x.Id==s.Position.Id).Select(x=>x.IsActive).SingleAsync());
        }
        s.Nav.Edit=false;Assert.IsType<ForbidResult>(await Position(db,s).OnPostToggleStatusAsync("hr-manager",s.Position.Id,Version(s.Position.RowVersion),default));
        Assert.Equal(events,await db.AuditLogs.CountAsync());
    }

    [Fact]
    public async Task Normal_master_changes_are_atomic_and_company_creation_is_attributed_to_its_target()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var catalog=new RoleDashboardCatalog();
        var page=Page(new CompanyModel(db,catalog,new RoleDashboardResolver(catalog),s.Nav,new CompanyContextService(db),new CompanySchemaService(db),new SystemParameterService(db,s.Current),s.Writer),s);
        var code=Guid.NewGuid().ToString("N")[..10];page.Input=new(){CompanyCode=code,CompanyName="New fictional company",CompanyType="Private",Country="Malaysia",IsActive=true};
        Assert.IsType<RedirectToPageResult>(await page.OnPostSaveAsync("hr-manager",default));var company=await db.Companies.SingleAsync(c=>c.CompanyCode==code);
        var log=await db.AuditLogs.SingleAsync(a=>a.EntityType=="Company"&&a.EntityId==company.Id);Assert.Equal(company.Id,log.CompanyId);Assert.Equal(s.Actor,log.UserId);Assert.Contains("CompanyName",log.MetadataJson);
        var position=await db.Positions.SingleAsync(p=>p.Id==s.Position.Id);position.PositionTitle="Changed fictional title";await s.Writer.SaveAsync(default);
        var change=await db.AuditLogs.SingleAsync(a=>a.EntityType=="Position"&&a.EntityId==position.Id);Assert.Contains("Fictional position",change.MetadataJson);Assert.Contains("Changed fictional title",change.MetadataJson);
        var failedCode=Guid.NewGuid().ToString("N");db.Add(new Company{CompanyCode=failedCode,CompanyName="Must roll back",IsActive=true});
        await Assert.ThrowsAsync<InvalidOperationException>(()=>new HrSetupWriteService(db,new RejectAudit(),s.Current).SaveAsync(default));
        Assert.False(await db.Companies.AnyAsync(c=>c.CompanyCode==failedCode));
    }
    private sealed class RejectAudit:IHrmsAuditWriter{public void Record(string t,AuditAction a,long id,string d,object m)=>throw new InvalidOperationException("Fictional audit failure");public void RecordChanges(string t,AuditAction a,long id,string d,string? s,IReadOnlyList<AuditChange> c)=>throw new InvalidOperationException("Fictional audit failure");}

    [Fact]
    public async Task Readiness_and_runtime_reads_do_not_migrate_backfill_or_insert_defaults()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var counts=(await db.SystemSettings.CountAsync(),await db.AuditLogs.CountAsync(),await db.JobGrades.CountAsync());
        await new CompanySchemaService(db).EnsureReadyAsync();await new BranchSiteSchemaService(db).EnsureReadyAsync();await new DepartmentSchemaService(db).EnsureReadyAsync();await new PositionSchemaService(db).EnsureReadyAsync();await new JobGradeSchemaService(db).EnsureReadyAsync();await new ReferenceDataSchemaService(db).EnsureReadyAsync();
        _=await new SystemParameterService(db,s.Current).GetRuntimeValuesAsync();Assert.Equal(counts,(await db.SystemSettings.CountAsync(),await db.AuditLogs.CountAsync(),await db.JobGrades.CountAsync()));
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{await using var tx=await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.companies DROP COLUMN registration_no");
            var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>new CompanySchemaService(db).EnsureReadyAsync());Assert.Contains("No database changes",error.Message);
            Assert.Equal(0,await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.columns WHERE object_id=OBJECT_ID(N'dbo.companies') AND name=N'registration_no'").SingleAsync());await tx.RollbackAsync();});
    }

    [Fact]
    public async Task Runtime_inherits_global_without_creating_company_rows_and_honors_existing_override()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var key="parameter.default_country";
        var global=await db.SystemSettings.SingleOrDefaultAsync(x=>x.SettingKey==key&&x.CompanyId==null);if(global==null){global=new(){SettingKey=key,IsActive=true};db.Add(global);}global.ValueJson="{\"value\":\"Fictional global system\"}";await db.SaveChangesAsync();
        var count=await db.SystemSettings.CountAsync();Assert.Equal("Fictional global system",(await new SystemParameterService(db,s.Current).GetRuntimeValuesAsync()).DefaultCountry);Assert.Equal(count,await db.SystemSettings.CountAsync());
        db.Add(new SystemSetting{CompanyId=s.Company.Id,SettingKey=key,IsActive=true,IsOverride=true,ValueJson="{\"value\":\"Fictional company system\"}"});await db.SaveChangesAsync();
        Assert.Equal("Fictional company system",(await new SystemParameterService(db,s.Current).GetRuntimeValuesAsync()).DefaultCountry);
    }
}
