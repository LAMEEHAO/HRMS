using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class ExistingEmployeeLoginTests(SqlServerFixture fixture):IClassFixture<SqlServerFixture>
{
    private sealed record Seed(long Company,long ForeignCompany,long Actor,long ActorEmployee,long Employee,long ForeignEmployee,long Group,long AdminGroup);
    private sealed record Bundle(ExistingEmployeeLoginService Service,AccountAdministrationService Accounts,PasswordLinkService Links,
        EmployeeLifecycleService Lifecycle,ExistingEmployeeLoginInput Input,IHttpContextAccessor Http,INavigationPermissionService Navigation,
        ISystemParameterService Parameters,IHrmsAuditWriter Audit,PersonalDataProtector Protector);
    private static ExistingEmployeeLoginInput Input(long group,string? email=null)=>new(){Email=email??Guid.NewGuid()+"@example.invalid",UserGroupId=group,ConfirmEmail=true};

    private async Task<Seed> SeedAsync(HrmsDbContext db)
    {
        // Match the existing live indexes; DDL is restricted to this disposable fixture database.
        await db.Database.ExecuteSqlRawAsync("""
            IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.users') AND name='UX_users_email') CREATE UNIQUE INDEX UX_users_email ON dbo.users(email);
            IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.users') AND name='UX_users_employee') CREATE UNIQUE INDEX UX_users_employee ON dbo.users(employee_id) WHERE employee_id IS NOT NULL;
            """);
        var now=DateTimeOffset.UtcNow;var key=Guid.NewGuid().ToString("N")[..10];
        var co=new Company{CompanyCode=key,CompanyName="Fictional login company",IsActive=true,CreatedAt=now};var foreign=new Company{CompanyCode=key+"X",CompanyName="Other fictional company",IsActive=true,CreatedAt=now};db.AddRange(co,foreign);await db.SaveChangesAsync();
        var branch=new BranchSite{CompanyId=co.Id,SiteCode=key,SiteName="Fictional site",CreatedAt=now};var dep=new Department{CompanyId=co.Id,DepartmentCode=key,DepartmentName="Fictional department",CreatedAt=now};var grade=new JobGrade{GradeCode=key,GradeName="Fictional grade",CreatedAt=now};db.AddRange(branch,dep,grade);await db.SaveChangesAsync();
        var position=new Position{CompanyId=co.Id,DepartmentId=dep.Id,PositionCode=key,PositionTitle="Fictional position",CreatedAt=now};db.Add(position);await db.SaveChangesAsync();
        Employee Staff(string name,long company)=>new(){CompanyId=company,EmployeeNo=key+name,FullName="Fictional "+name,BranchId=branch.Id,DepartmentId=dep.Id,PositionId=position.Id,JobGradeId=grade.Id,IsActive=true,DateOfJoining=DateOnly.FromDateTime(now.UtcDateTime.AddMonths(-1)),CreatedAt=now};
        var actorEmployee=Staff("Administrator",co.Id);var employee=Staff("ExistingStaff",co.Id);var foreignEmployee=Staff("ForeignStaff",foreign.Id);db.AddRange(actorEmployee,employee,foreignEmployee);await db.SaveChangesAsync();
        var actor=new UserAccount{EmployeeId=actorEmployee.Id,Email=key+"admin@example.invalid",IsActive=true,CreatedAt=now,UpdatedAt=now,PasswordChangedAt=now};actor.PasswordHash=SqlServerFixture.Hasher.HashPassword(actor,"Fictional-Admin!123");db.Add(actor);await db.SaveChangesAsync();
        async Task<Role> Role(string code){var r=await db.Roles.SingleOrDefaultAsync(r=>r.RoleCode==code);if(r!=null)return r;r=new(){RoleCode=code,RoleName=code,IsActive=true,IsSystemRole=true,CreatedAt=now};db.Add(r);await db.SaveChangesAsync();return r;}
        var admin=await Role("SYSTEM_DEVELOPER");var group=await Role("EMPLOYEE");await Role("SUPER_ADMIN");await Role("HR_MANAGER");
        db.Add(new UserRole{UserId=actor.Id,RoleId=admin.Id,IsPrimary=true,ValidFrom=DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1))});
        if(!await db.Modules.AnyAsync(m=>m.RouteSlug=="employee-list"))db.Add(new Module{ModuleCode="LOGIN_DIRECTORY",ModuleName="Employee List",ModuleType="PAGE",RouteSlug="employee-list",WorkspaceScope="COMPANY",DataScope="COMPANY",IsActive=true,IsSensitive=true,SupportsCreate=true,SupportsEdit=true,SupportsApprove=true,SupportsDelete=true,SupportsExport=true});
        db.Add(new EmployeeSalaryHistory{EmployeeId=employee.Id,BasicSalary=1234,EffectiveFrom=DateOnly.FromDateTime(now.UtcDateTime.AddMonths(-1)),CreatedAt=now});await db.SaveChangesAsync();
        return new(co.Id,foreign.Id,actor.Id,actorEmployee.Id,employee.Id,foreignEmployee.Id,group.Id,admin.Id);
    }

    private Bundle Services(HrmsDbContext db,Seed s,IHrmsEmailSender? sender=null,INavigationPermissionService? substitute=null,IHrmsAuditWriter? auditOverride=null,IHttpContextAccessor? requestHttp=null)
    {
        var http=requestHttp??new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,s.Actor.ToString()),new Claim(ClaimTypes.Role,"SYSTEM_DEVELOPER"),new Claim(CompanyClaims.CompanyId,s.Company.ToString()),new Claim("employee_id",s.ActorEmployee.ToString())},"Test"))}};
        var current=new CurrentCompanyContext(http);var parameters=new SystemParameterService(db,current);var time=new CompanyTimeService(db,current);var companies=new CompanyContextService(db,time);IHrmsAuditWriter audit=auditOverride??new HrmsAuditWriter(db,http);
        var nav=substitute??new NavigationPermissionService(db,new RoleDashboardCatalog(),new MemoryCache(new MemoryCacheOptions()),new NavigationCacheSignal(),Options.Create(new NavigationOptions{DatabaseDriven=true,CacheSeconds=0}),NullLogger<NavigationPermissionService>.Instance,http,time);
        var groups=new UserGroupGrantService(db,nav,http);var lifecycle=new EmployeeLifecycleService(db,audit,http,current,parameters,time);
        var protector=PersonalDataProtector.CreateForStandaloneVerifier(new EphemeralDataProtectionProvider(),new EnvironmentStub());
        var creation=new EmployeeCreationService(db,lifecycle,audit,protector,parameters,SqlServerFixture.Hasher,groups);
        var resets=new PasswordResetService(db,SqlServerFixture.Hasher,Options.Create(new HrmsLogin.Options.AuthenticationOptions()));
        var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Recruitment:PublicBaseUrl","https://fictional.example.invalid"}}).Build());
        var links=new PasswordLinkService(db,resets,sender??new RecordingEmailSender(),settings,NullLogger<PasswordLinkService>.Instance);
        var accounts=new AccountAdministrationService(db,nav,current,time,audit,links);
        return new(new(db,lifecycle,creation,accounts,groups,nav,current,companies,http,audit,links,NullLogger<ExistingEmployeeLoginService>.Instance),accounts,links,lifecycle,Input(s.Group),http,nav,parameters,audit,protector);
    }
    private static EmployeeListModel Page(HrmsDbContext db,Bundle b)=>new(db,new RoleDashboardCatalog(),b.Navigation,b.Parameters,b.Audit,b.Lifecycle,new AddEmployeeAccessService(b.Navigation),b.Accounts,b.Protector,b.Service,new ShiftAssignmentService(db,b.Audit)){PageContext=new PageContext{HttpContext=b.Http.HttpContext!}};

    [Fact]
    public async Task Creates_one_linked_login_without_altering_staff_salary_existing_roles_or_company_grants()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var sender=new RecordingEmailSender();var b=Services(db,s,sender);b.Input.Email="  Person."+Guid.NewGuid().ToString("N")+"@EXAMPLE.INVALID  ";
        var staffBefore=JsonSerializer.Serialize(await db.Employees.AsNoTracking().OrderBy(e=>e.Id).ToListAsync());
        var salaryBefore=JsonSerializer.Serialize(await db.Set<EmployeeSalaryHistory>().AsNoTracking().OrderBy(e=>e.Id).ToListAsync());var usersBefore=await db.Users.CountAsync();var roleBefore=await db.UserRoles.Where(r=>r.UserId==s.Actor).Select(r=>r.Id).ToArrayAsync();
        var periodStart=new DateOnly(DateTime.Today.Year,DateTime.Today.Month,1);var periodEnd=periodStart.AddMonths(1).AddDays(-1);
        // The employee/salary selection used by PayrollRun; no login or administrator role is involved.
        async Task<long[]> PayrollSelection()=>await db.Employees.Where(e=>db.Set<EmployeeSalaryHistory>().Any(salary=>salary.EmployeeId==e.Id&&salary.BasicSalary>0&&salary.EffectiveFrom<=periodEnd&&(salary.EffectiveTo==null||salary.EffectiveTo>=periodStart))).OrderBy(e=>e.Id).Select(e=>e.Id).ToArrayAsync();
        var payrollBefore=await PayrollSelection();Assert.Contains(s.Employee,payrollBefore);
        var result=await b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default);
        var user=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==result.UserId);Assert.Equal(s.Employee,user.EmployeeId);Assert.Equal(b.Input.Email.Trim().ToLowerInvariant(),user.Email);Assert.Equal(usersBefore+1,await db.Users.CountAsync());
        Assert.True(user.MustChangePassword);Assert.Null(user.PasswordChangedAt);Assert.True(user.IsActive);Assert.Equal(SetupLinkResult.Sent,result.Setup);
        var grant=Assert.Single(await db.UserRoles.Where(r=>r.UserId==user.Id).ToListAsync());Assert.Equal(s.Group,grant.RoleId);Assert.True(grant.IsPrimary);
        Assert.Empty(await db.UserCompanyAccesses.Where(c=>c.UserId==user.Id).ToListAsync());Assert.Equal(roleBefore,await db.UserRoles.Where(r=>r.UserId==s.Actor).Select(r=>r.Id).ToArrayAsync());
        Assert.Equal(staffBefore,JsonSerializer.Serialize(await db.Employees.AsNoTracking().OrderBy(e=>e.Id).ToListAsync()));Assert.Equal(salaryBefore,JsonSerializer.Serialize(await db.Set<EmployeeSalaryHistory>().AsNoTracking().OrderBy(e=>e.Id).ToListAsync()));
        Assert.Equal(payrollBefore,await PayrollSelection());
        Assert.Equal(user.Email,Assert.Single(sender.Messages).To);Assert.Equal(s.Actor,(await db.AuditLogs.SingleAsync(a=>a.EntityType=="UserAccount"&&a.EntityId==user.Id)).UserId);
        var audit=string.Join(" ",await db.AuditLogs.Where(a=>a.EntityId==user.Id||a.EntityId==s.Employee).Select(a=>a.MetadataJson).ToListAsync());Assert.DoesNotContain(user.PasswordHash,audit);Assert.DoesNotContain("ResetPassword?",audit);Assert.DoesNotContain("token=",audit);
    }

    [Theory]
    [InlineData("email","bad")][InlineData("email","")][InlineData("email","has space@example.invalid")][InlineData("email","x@localhost")][InlineData("group","0")][InlineData("confirmation","false")]
    public async Task Validates_email_group_and_employee_mailbox_confirmation(string kind,string value)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var b=Services(db,s);if(kind=="email")b.Input.Email=value;if(kind=="group")b.Input.UserGroupId=0;if(kind=="confirmation")b.Input.ConfirmEmail=false;
        var ex=await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));Assert.StartsWith("CreateLogin.",ex.Field);Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
        Assert.Contains(await db.AuditLogs.Where(a=>a.EntityType=="EmployeeLoginCreation").ToListAsync(),a=>a.ActionDescription!.Contains("RejectedOrFailed"));
    }

    [Theory]
    [InlineData(false,false)][InlineData(true,false)][InlineData(false,true)]
    public async Task Existing_active_disabled_and_archived_accounts_are_never_replaced(bool disabled,bool deleted)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var id=await fixture.AddUserAsync(Guid.NewGuid()+"@example.invalid",active:!disabled,deleted:deleted);var existing=await db.Users.SingleAsync(u=>u.Id==id);existing.EmployeeId=s.Employee;await db.SaveChangesAsync();var hash=existing.PasswordHash;
        var sender=new RecordingEmailSender();var b=Services(db,s,sender);Assert.False((await b.Service.OptionsAsync(s.Employee,b.Http.HttpContext!.User,default)).Allowed);
        await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));
        Assert.Single(await db.Users.Where(u=>u.EmployeeId==s.Employee).ToListAsync());Assert.Equal(hash,(await db.Users.AsNoTracking().SingleAsync(u=>u.Id==id)).PasswordHash);Assert.Empty(sender.Messages);
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task Duplicate_email_normalization_includes_deleted_accounts(bool deleted)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var email=Guid.NewGuid()+"@example.invalid";await fixture.AddUserAsync(email,deleted:deleted);var b=Services(db,s);b.Input.Email="  "+email.ToUpperInvariant()+"  ";
        var ex=await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));Assert.Equal("CreateLogin.Email",ex.Field);Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
    }

    [Theory]
    [InlineData("inactive")][InlineData("deleted")][InlineData("foreign")][InlineData("role-revoked")][InlineData("actor-disabled")]
    public async Task Employee_and_actor_state_and_company_boundaries_are_enforced(string kind)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var b=Services(db,s);var id=s.Employee;
        if(kind=="foreign")id=s.ForeignEmployee;
        if(kind=="inactive")(await db.Employees.SingleAsync(e=>e.Id==s.Employee)).IsActive=false;
        if(kind=="deleted")(await db.Employees.SingleAsync(e=>e.Id==s.Employee)).DeletedAt=DateTimeOffset.UtcNow;
        if(kind=="role-revoked")db.UserRoles.RemoveRange(await db.UserRoles.Where(r=>r.UserId==s.Actor).ToListAsync());
        if(kind=="actor-disabled")(await db.Users.SingleAsync(u=>u.Id==s.Actor)).IsActive=false;
        await db.SaveChangesAsync();await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(id,b.Input,b.Http.HttpContext!.User,default));Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==id));
    }

    [Theory]
    [InlineData("SYSTEM_DEVELOPER")][InlineData("SUPER_ADMIN")]
    public async Task Forged_administrator_group_ids_are_rejected(string code)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var b=Services(db,s);b.Input.UserGroupId=await db.Roles.Where(r=>r.RoleCode==code).Select(r=>r.Id).SingleAsync();
        var ex=await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));Assert.Equal("CreateLogin.UserGroupId",ex.Field);Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
        Assert.DoesNotContain((await b.Service.OptionsAsync(s.Employee,b.Http.HttpContext!.User,default)).Groups,g=>g.Code==code);
    }

    [Fact]
    public async Task Concurrent_and_repeated_submissions_create_one_account_and_send_one_email()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var email=Guid.NewGuid()+"@example.invalid";var sender=new RecordingEmailSender();
        var outcomes=await Task.WhenAll(Enumerable.Range(0,4).Select(async _=>{await using var context=fixture.NewContext();var b=Services(context,s,sender);try{return(await b.Service.CreateAsync(s.Employee,Input(s.Group,email),b.Http.HttpContext!.User,default)).UserId;}catch(LoginCreationRuleException){return(long?)null;}}));
        Assert.Single(outcomes,id=>id!=null);Assert.Single(await db.Users.Where(u=>u.EmployeeId==s.Employee).ToListAsync());Assert.Single(sender.Messages);
        var retry=Services(db,s,sender);await Assert.ThrowsAsync<LoginCreationRuleException>(()=>retry.Service.CreateAsync(s.Employee,Input(s.Group,email),retry.Http.HttpContext!.User,default));Assert.Single(sender.Messages);
    }

    [Fact]
    public async Task Mail_failure_preserves_committed_account_and_authorized_resend_revokes_previous_token()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var failing=new FailingMail(db);var b=Services(db,s,failing);
        var result=await b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default);Assert.Equal(SetupLinkResult.Failed,result.Setup);Assert.Single(await db.Users.Where(u=>u.EmployeeId==s.Employee).ToListAsync());
        Assert.True(failing.Called);Assert.False(failing.SawTransaction);
        var old=await db.PasswordResetTokens.AsNoTracking().SingleAsync(t=>t.UserId==result.UserId);var sender=new RecordingEmailSender();var retry=Services(db,s,sender);
        Assert.Equal(SetupLinkResult.Sent,await retry.Accounts.ResendSetupLinkAsync(s.Employee,default));Assert.Single(sender.Messages);Assert.NotNull((await db.PasswordResetTokens.AsNoTracking().SingleAsync(t=>t.Id==old.Id)).RevokedAt);
        Assert.Single(await db.Users.Where(u=>u.EmployeeId==s.Employee).ToListAsync());
    }

    [Fact]
    public async Task Setup_token_is_48_hour_single_use_and_normal_authentication_works_only_with_the_new_password()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var sender=new RecordingEmailSender();var b=Services(db,s,sender);var result=await b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default);
        var message=Assert.Single(sender.Messages);var url=message.Text.Split('\n').Single(line=>line.StartsWith("https://fictional.example.invalid/ResetPassword?"));var query=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(url).Query);var token=query["token"].ToString();
        var savedToken=await db.PasswordResetTokens.AsNoTracking().SingleAsync(t=>t.UserId==result.UserId);Assert.InRange((savedToken.ExpiresAt-savedToken.CreatedAt).TotalHours,47.99,48.01);
        var auth=new HrmsLogin.Services.AuthenticationService(db,SqlServerFixture.Hasher,Options.Create(new HrmsLogin.Options.AuthenticationOptions()));Assert.False((await auth.AuthenticateAsync(result.Email,"Welcome@2026!x",null,default)).Succeeded);
        var reset=new PasswordResetService(db,SqlServerFixture.Hasher,Options.Create(new HrmsLogin.Options.AuthenticationOptions()));Assert.True(await reset.ResetPasswordAsync(result.Email,token,"Fictional-New!Password123",default));Assert.False(await reset.ResetPasswordAsync(result.Email,token,"Second-Fictional!123",default));
        db.ChangeTracker.Clear();Assert.True((await auth.AuthenticateAsync(result.Email,"Fictional-New!Password123",null,default)).Succeeded);var account=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==result.UserId);Assert.False(account.MustChangePassword);Assert.NotNull(account.PasswordChangedAt);
    }

    private sealed class FailingMail(HrmsDbContext db):IHrmsEmailSender
    {
        public bool Called;public bool SawTransaction;
        public Task SendPasswordResetAsync(string email,string url,CancellationToken ct)=>throw new InvalidOperationException("Fictional mail unavailable");
        public Task SendAsync(EmailMessage message,CancellationToken ct){Called=true;SawTransaction=db.Database.CurrentTransaction!=null;throw new InvalidOperationException("Fictional mail unavailable");}
    }

    [Theory]
    [InlineData("UX_users_email")][InlineData("UX_users_employee")]
    public async Task Missing_uniqueness_guards_fail_closed_without_automatic_schema_changes(string index)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var b=Services(db,s);
        // Fixed allow-listed index names, only on this class's disposable fixture database.
        if(index=="UX_users_email")await db.Database.ExecuteSqlRawAsync("DROP INDEX UX_users_email ON dbo.users");
        else await db.Database.ExecuteSqlRawAsync("DROP INDEX UX_users_employee ON dbo.users");
        try
        {
            var ex=await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));Assert.Contains("indexes",ex.Message);
            Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
        }
        finally
        {
            if(index=="UX_users_email")await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX UX_users_email ON dbo.users(email)");
            else await db.Database.ExecuteSqlRawAsync("CREATE UNIQUE INDEX UX_users_employee ON dbo.users(employee_id) WHERE employee_id IS NOT NULL");
        }
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task Inactive_or_deleted_groups_cannot_be_granted(bool deleted)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var role=new Role{RoleCode=Guid.NewGuid().ToString("N"),RoleName="Unavailable fixture group",IsActive=deleted,DeletedAt=deleted?DateTimeOffset.UtcNow:null,CreatedAt=DateTimeOffset.UtcNow};db.Add(role);await db.SaveChangesAsync();var b=Services(db,s);b.Input.UserGroupId=role.Id;
        var ex=await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));Assert.Equal("CreateLogin.UserGroupId",ex.Field);Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
    }

    [Fact]
    public async Task Concurrent_email_reuse_across_different_employees_creates_only_one_account()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var second=await SeedAsync(db);var sender=new RecordingEmailSender();var email=Guid.NewGuid()+"@example.invalid";
        var outcomes=await Task.WhenAll(new[]{s,second}.Select(async seed=>{await using var context=fixture.NewContext();var b=Services(context,seed,sender);try{return(await b.Service.CreateAsync(seed.Employee,Input(seed.Group,email),b.Http.HttpContext!.User,default)).UserId;}catch(LoginCreationRuleException){return(long?)null;}}));
        Assert.Single(outcomes,id=>id!=null);Assert.Single(await db.Users.Where(u=>u.Email==email).ToListAsync());Assert.Single(sender.Messages);
    }

    [Theory]
    [InlineData("TEAM")][InlineData("SELF")]
    public async Task Narrow_module_scope_cannot_be_used_to_create_company_login_access(string scope)
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="employee-list");module.DataScope=scope;await db.SaveChangesAsync();
        try{var b=Services(db,s);Assert.False(await b.Service.CanCreateAsync(b.Http.HttpContext!.User,default));await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));}
        finally{module.DataScope="COMPANY";db.Update(module);await db.SaveChangesAsync();}
    }

    [Fact]
    public async Task Unauthenticated_or_mismatched_individual_cannot_create_access()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var b=Services(db,s);
        Assert.False(await b.Service.CanCreateAsync(new ClaimsPrincipal(new ClaimsIdentity()),default));
        var other=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,(s.Actor+1).ToString()),new Claim(CompanyClaims.CompanyId,s.Company.ToString()),new Claim(ClaimTypes.Role,"SYSTEM_DEVELOPER")},"Fictional forged"));
        Assert.False(await b.Service.CanCreateAsync(other,default));Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));
    }

    [Fact]
    public async Task Failure_before_commit_rolls_back_both_account_and_membership()
    {
        await using var db=fixture.NewContext();var s=await SeedAsync(db);var sender=new RecordingEmailSender();var b=Services(db,s,sender,auditOverride:new RejectCreationAudit());
        var count=await db.UserRoles.CountAsync();await Assert.ThrowsAsync<LoginCreationRuleException>(()=>b.Service.CreateAsync(s.Employee,b.Input,b.Http.HttpContext!.User,default));
        Assert.False(await db.Users.AnyAsync(u=>u.EmployeeId==s.Employee));Assert.Equal(count,await db.UserRoles.CountAsync());Assert.Empty(sender.Messages);
    }
    private sealed class RejectCreationAudit:IHrmsAuditWriter
    {
        public void Record(string entity,AuditAction action,long id,string description,object metadata)=>throw new EmployeeRuleException("Fictional audit failure");
        public void RecordChanges(string entity,AuditAction action,long id,string description,string? section,IReadOnlyList<AuditChange> changes)=>throw new EmployeeRuleException("Fictional audit failure");
    }
    private sealed class EnvironmentStub:IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="HRMS.Tests";public string ContentRootPath{get;set;}=Path.GetTempPath();public string WebRootPath{get;set;}=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
    }
}
