using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using OtpNet;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmergencyAccessTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private const string Password = "Emergency-Test-Passw0rd!";
    private const string Seed = "JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP";
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private sealed class TestClock : TimeProvider {
        public DateTimeOffset At = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => At;
        public void Next() => At = At.AddSeconds(31);
    }
    private sealed class HostEnvironment : IWebHostEnvironment {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class FixedHttp : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    private sealed record Scenario(long Company, long Owner, long Reviewer, long Staff, long OtherCompany, long ForeignStaff,
        long Employee, TestClock Clock, FixedHttp Http, EmergencyAccessOptions Options, HostEnvironment Environment);
    private async Task<Scenario> SetupAsync()
    {
        await using var db = fixture.NewContext();
        var now = DateTimeOffset.UtcNow;
        var company = new Company { CompanyCode = Guid.NewGuid().ToString("N"), CompanyName = "Emergency test", CreatedAt = now };
        var other = new Company { CompanyCode = Guid.NewGuid().ToString("N"), CompanyName = "Other test", CreatedAt = now };
        db.AddRange(company, other); await db.SaveChangesAsync();
        async Task<UserAccount> User(long c) {
            var employee = new Employee { CompanyId = c, FullName = "Fictional test staff", IsActive = true, CreatedAt = now };
            db.Add(employee); await db.SaveChangesAsync();
            var u = new UserAccount { EmployeeId = employee.Id, Email = Guid.NewGuid()+"@example.invalid", IsActive = true, CreatedAt = now, UpdatedAt = now };
            u.PasswordHash = SqlServerFixture.Hasher.HashPassword(u, Password); db.Add(u); await db.SaveChangesAsync(); return u;
        }
        var owner = await User(company.Id); var reviewer = await User(company.Id); var staff = await User(company.Id); var foreign = await User(other.Id);
        foreach (var pair in new[] { (owner, reviewer), (reviewer, owner) }) {
            db.Add(new EmergencyAccessGrant { UserId=pair.Item1.Id, CompanyId=company.Id, ApprovedByUserId=pair.Item2.Id,
                CanOperate=true, CanApprove=true, Tasks=EmergencyAccessService.AllTasks, IsActive=true, ValidFrom=now.AddDays(-1), ValidUntil=now.AddDays(1) });
            db.Add(new EmergencyMfaCredential { UserId=pair.Item1.Id, ConfirmedAt=now,
                ProtectedSecret=protection.CreateProtector("HRMS.Emergency.Mfa.v1").Protect(Seed), EnrollmentExpiresAt=now.AddMinutes(10) });
        }
        await db.SaveChangesAsync();
        var s = new Scenario(company.Id,owner.Id,reviewer.Id,staff.Id,other.Id,foreign.Id,owner.EmployeeId!.Value,
            new TestClock(), new FixedHttp(), new EmergencyAccessOptions { Enabled=true }, new HostEnvironment());
        As(s,owner.Id); return s;
    }
    private static void As(Scenario s,long user,string? cookie=null,string? instance=null,long? company=null) {
        var context = new DefaultHttpContext(); context.Response.Body = new MemoryStream();
        context.User=new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier,user.ToString()),new Claim(ClaimTypes.Role,"SUPER_ADMIN"),
            new Claim(CompanyClaims.CompanyId,(company??s.Company).ToString()),SessionStamp.ClaimFor(null),
            new Claim(EmergencyAccessService.LoginClaim,instance??new string((char)('A'+user%20),64)),
            new Claim(EmergencyAccessService.LoginStartedClaim,s.Clock.At.AddMinutes(-5).ToUnixTimeMilliseconds().ToString()),
            new Claim("employee_id","999999999") // audit must use actual DB identity, not this claim
        },"Test"));
        if(cookie!=null)context.Request.Headers.Cookie=$"{EmergencyAccessService.CookieName}={cookie}";
        s.Http.HttpContext=context;
    }
    private EmergencyAccessService Service(Scenario s) {
        using var db=fixture.NewContext();
        var options=new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(db.Database.GetConnectionString(),sql=>sql.EnableRetryOnFailure(3)).Options;
        return new(options,s.Http,Options.Create(s.Options),Options.Create(new NavigationOptions()),s.Environment,protection,SqlServerFixture.Hasher,s.Clock);
    }
    private static string Code(Scenario s,string seed=Seed) => new Totp(Base32Encoding.ToBytes(seed)).ComputeTotp(s.Clock.At.UtcDateTime);
    private async Task<(Guid Id,string Cookie)> Activate(Scenario s,EmergencyTask tasks=EmergencyAccessService.AllTasks) {
        var id=await Service(s).RequestAsync("Verified fictional incident",tasks,Password,Code(s),default);
        As(s,s.Reviewer); await Service(s).ApproveAsync(id,true,Password,Code(s),default);
        s.Clock.Next(); As(s,s.Owner); var cookie=await Service(s).ActivateAsync(id,Password,Code(s),default);
        As(s,s.Owner,cookie); return(id,cookie);
    }
    [Fact] public async Task IndividualApprovalActivationAndTerminationAreAttributedWithoutChangingStaffOrRoles() {
        var s=await SetupAsync(); await using var db=fixture.NewContext();
        var original=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==s.Owner);
        var (id,cookie)=await Activate(s);
        Assert.Equal(64,cookie.Length); Assert.NotNull(await Service(s).ResolveModeAsync(default));
        var row=await db.Set<EmergencyAccessSession>().AsNoTracking().SingleAsync(x=>x.Id==id);
        Assert.Equal(TimeSpan.FromMinutes(15),row.ExpiresAt-row.ActivatedAt!.Value);
        Assert.Equal(s.Reviewer,row.ApproverUserId); Assert.NotEqual(cookie,row.SecretHash);
        var audit=await db.AuditLogs.Where(a=>a.EntityType=="EmergencyAccess"&&a.UserId==s.Owner).ToListAsync();
        Assert.Contains(audit,a=>a.ActionDescription=="Emergency access activated");
        Assert.All(audit,a=> { Assert.DoesNotContain(Password,a.MetadataJson); Assert.DoesNotContain(Seed,a.MetadataJson); Assert.DoesNotContain(cookie,a.MetadataJson); Assert.DoesNotContain("999999999",a.MetadataJson); });
        Assert.Contains(audit,a=>JsonDocument.Parse(a.MetadataJson!).RootElement.GetProperty("employeeId").GetInt64()==s.Employee);
        Assert.NotEmpty(await Service(s).ReviewAuditAsync(id,default));
        await Service(s).TerminateAsync(id,"","",default); Assert.Null(await Service(s).ResolveModeAsync(default));
        var after=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==s.Owner);
        Assert.Equal(original.EmployeeId,after.EmployeeId); Assert.Equal(original.PasswordHash,after.PasswordHash);
        Assert.Empty(await db.UserRoles.Where(r=>r.UserId==s.Owner).ToListAsync());
    }
    [Theory][InlineData(false)][InlineData(true)]
    public async Task DisabledAndProductionWithoutExplicitControlsDenyActivation(bool production) {
        var s=await SetupAsync(); if(production) { s.Environment.EnvironmentName="Production";s.Options.ProductionEnabled=true; } else s.Options.Enabled=false;
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).RequestAsync("Incident verified",EmergencyTask.Diagnostics,Password,Code(s),default));
        Assert.False(await Service(s).CanOpenAsync(default));
    }
    [Fact] public async Task ProductionRequiresHttpsEvenWithFlags() {
        var s=await SetupAsync();s.Environment.EnvironmentName="Production";s.Options.ProductionEnabled=true;s.Options.ProductionControlsApproved=true;
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).StatusAsync(default));
    }
    [Theory][InlineData("reason")][InlineData("scope")][InlineData("password")][InlineData("mfa")][InlineData("unauthorized")]
    public async Task InvalidRequestsFailAndPersistAudit(string invalid) {
        var s=await SetupAsync();if(invalid=="unauthorized")As(s,s.Staff);
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).RequestAsync(invalid=="reason"?"": "Verified incident",invalid=="scope"?(EmergencyTask)128:EmergencyTask.Diagnostics,
            invalid=="password"?"wrong":Password,invalid=="mfa"?"wrong":Code(s),default));
        await using var db=fixture.NewContext();Assert.Empty(await db.Set<EmergencyAccessSession>().Where(x=>x.UserId==s.Owner).ToListAsync());
        Assert.True(await db.AuditLogs.AnyAsync(a=>a.UserId==(invalid=="unauthorized"?s.Staff:s.Owner)&&a.EntityType=="EmergencyAccess"));
    }
    [Fact] public async Task IndependentApprovalCannotBeByRequesterOrAliasedEmployee() {
        var s=await SetupAsync();var id=await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);
        s.Clock.Next();await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ApproveAsync(id,true,Password,Code(s),default));
        await using var db=fixture.NewContext();var reviewer=await db.Users.SingleAsync(u=>u.Id==s.Reviewer);reviewer.EmployeeId=s.Employee;await db.SaveChangesAsync();
        As(s,s.Reviewer); await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ApproveAsync(id,true,Password,Code(s),default));
    }
    [Fact] public async Task MissingApproverNeverFallsBackToSelfAndRejectIsTerminal() {
        var s=await SetupAsync();var id=await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);
        s.Clock.Next(); await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ActivateAsync(id,Password,Code(s),default));
        As(s,s.Reviewer);await Service(s).ApproveAsync(id,false,Password,Code(s),default);
        s.Clock.Next();As(s,s.Owner);await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ActivateAsync(id,Password,Code(s),default));
    }
    [Fact] public async Task MfaReplayAfterBusinessRollbackIsRejectedAndFailuresLock() {
        var s=await SetupAsync();var id=await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);
        s.Clock.Next();var otp=Code(s);
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ApproveAsync(id,true,Password,otp,default)); // valid MFA, invalid independent approval
        var replay=await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ActivateAsync(id,Password,otp,default));Assert.Equal("mfa_failed",replay.Code);
        for(var i=0;i<4;i++)await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ActivateAsync(id,Password,"invalid",default));
        s.Clock.Next();var locked=await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ActivateAsync(id,Password,Code(s),default));Assert.Equal("mfa_unavailable",locked.Code);
    }
    [Fact] public async Task DuplicateRequestsAndDecisionsDoNotCreateMultipleSessions() {
        var s=await SetupAsync();var id=await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);
        s.Clock.Next();await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).RequestAsync("Retried incident",EmergencyTask.Diagnostics,Password,Code(s),default));
        As(s,s.Reviewer);await Service(s).ApproveAsync(id,true,Password,Code(s),default);
        s.Clock.Next();await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ApproveAsync(id,true,Password,Code(s),default));
        await using var db=fixture.NewContext();Assert.Single(await db.Set<EmergencyAccessSession>().Where(x=>x.UserId==s.Owner).ToListAsync());
    }
    [Theory][InlineData("expiry")][InlineData("grant")][InlineData("password")][InlineData("company")][InlineData("disabled")][InlineData("approver")][InlineData("employee")][InlineData("approver_employee")]
    public async Task ActiveSessionFailsClosedAfterSecurityStateChanges(string change) {
        var s=await SetupAsync();var(id,cookie)=await Activate(s);
        await using var db=fixture.NewContext();
        switch(change) {
            case "expiry":s.Clock.At=s.Clock.At.AddMinutes(15);break;
            case "grant":(await db.Set<EmergencyAccessGrant>().SingleAsync(g=>g.UserId==s.Owner)).IsActive=false;break;
            case "password":(await db.Users.SingleAsync(u=>u.Id==s.Owner)).PasswordChangedAt=s.Clock.At;break;
            case "company":As(s,s.Owner,cookie,company:s.OtherCompany);break;
            case "disabled":s.Options.Enabled=false;break;
            case "approver":(await db.Users.SingleAsync(u=>u.Id==s.Reviewer)).IsActive=false;break;
            case "employee":(await db.Users.SingleAsync(u=>u.Id==s.Owner)).EmployeeId=(await db.Users.SingleAsync(u=>u.Id==s.Staff)).EmployeeId;break;
            case "approver_employee":(await db.Users.SingleAsync(u=>u.Id==s.Reviewer)).EmployeeId=(await db.Users.SingleAsync(u=>u.Id==s.Staff)).EmployeeId;break;
        }
        await db.SaveChangesAsync();var mode=await Service(s).ResolveModeAsync(default);Assert.NotNull(mode);Assert.False(mode!.ValidToken);Assert.NotEqual("ACTIVE",mode.Session.State);
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).DiagnosticsAsync(id,default));
    }
    [Fact] public async Task ActiveModeBlocksEveryBusinessRouteEvenForSuperAdminAndWithoutModeCookie() {
        var s=await SetupAsync();var(id,cookie)=await Activate(s);As(s,s.Owner); // deleting secret cannot exit mode
        var invoked=false;var middleware=new EmergencyAccessMiddleware(_=>{invoked=true;return Task.CompletedTask;});
        foreach(var path in new[]{"/Payroll/PayrollRun","/Leave/LeaveApproval","/Dashboard/UserAccessGroupSetup","/api/forged","/Dashboard/EmergencyTasks"}) {
            s.Http.HttpContext!.Request.Path=path;await middleware.InvokeAsync(s.Http.HttpContext,Service(s));Assert.False(invoked);Assert.Equal(403,s.Http.HttpContext.Response.StatusCode);
        }
        As(s,s.Owner,cookie);s.Http.HttpContext!.Request.Path=EmergencyAccessService.ConsolePath;s.Http.HttpContext.Request.Method="POST";s.Http.HttpContext.Request.QueryString=new("?handler=Decision");
        await middleware.InvokeAsync(s.Http.HttpContext,Service(s));Assert.False(invoked);
        As(s,s.Owner,new string('0',64));Assert.False((await Service(s).ResolveModeAsync(default))!.ValidToken);
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).DiagnosticsAsync(id,default));
        As(s,s.Owner,cookie,instance:new string('Z',64));Assert.Null(await Service(s).ResolveModeAsync(default));
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).DiagnosticsAsync(id,default));
    }
    [Fact] public async Task NarrowScopeAndProtectedTargetsCannotBeBypassedWithForgedIds() {
        var s=await SetupAsync();var(id,cookie)=await Activate(s,EmergencyTask.Diagnostics);
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).UnlockAsync(id,s.Staff,default));
        Assert.NotNull(await Service(s).DiagnosticsAsync(id,default));await Service(s).TerminateAsync(id,"","",default);
        s.Clock.Next();As(s,s.Owner);(id,cookie)=await Activate(s);
        foreach(var user in new[]{s.Owner,s.Reviewer,s.ForeignStaff}) await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).UnlockAsync(id,user,default));
        await using var db=fixture.NewContext();var role=new Role { RoleCode="SUPER_ADMIN",RoleName="Test privileged",IsActive=true };db.Add(role);await db.SaveChangesAsync();
        db.Add(new UserRole{UserId=s.Staff,RoleId=role.Id,ValidFrom=DateOnly.FromDateTime(DateTime.UtcNow)});await db.SaveChangesAsync();
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).UnlockAsync(id,s.Staff,default));
    }
    [Fact] public async Task UnlockAndRevocationAreAtomicAuditedAndDoNotChangePasswordsOrEmployeeRecords() {
        var s=await SetupAsync();await using(var db=fixture.NewContext()){var u=await db.Users.SingleAsync(x=>x.Id==s.Staff);u.LockedAt=s.Clock.At;u.FailedLoginAttempts=5;await db.SaveChangesAsync();}
        var(id,cookie)=await Activate(s);var before=await fixture.GetUserAsync(s.Staff);
        await Service(s).UnlockAsync(id,s.Staff,default);await Service(s).RevokeLoginsAsync(id,s.Staff,default);
        var after=await fixture.GetUserAsync(s.Staff);Assert.Null(after.LockedAt);Assert.Equal(0,after.FailedLoginAttempts);Assert.Equal(before.PasswordHash,after.PasswordHash);Assert.Equal(before.EmployeeId,after.EmployeeId);
        await using var fresh=fixture.NewContext();var checker=new EmergencyLoginRevocationChecker(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(fresh.Database.GetConnectionString()).Options);
        Assert.True(await checker.IsRevokedAsync(s.Staff,s.Clock.At.AddMinutes(-1),default));Assert.False(await checker.IsRevokedAsync(s.Staff,s.Clock.At.AddSeconds(1),default));
        Assert.True(await fresh.AuditLogs.AnyAsync(a=>a.UserId==s.Owner&&a.EntityId==s.Staff&&a.ActionDescription=="Staff login sessions revoked"));
    }
    [Fact] public async Task PasswordFailuresPersistAndLockNormalAccount() {
        var s=await SetupAsync();for(var i=0;i<5;i++)await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,"wrong",Code(s),default));
        Assert.NotNull((await fixture.GetUserAsync(s.Owner)).LockedAt);
    }
    [Fact] public async Task MfaEnrollmentIsIndividualAndConfirmedBeforeRequests() {
        var s=await SetupAsync();await using(var db=fixture.NewContext()){await db.Set<EmergencyMfaCredential>().Where(x=>x.UserId==s.Owner).ExecuteDeleteAsync();}
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default));
        var secret=await Service(s).BeginEnrollmentAsync(Password,default);Assert.NotEqual(Seed,secret);
        await Service(s).ConfirmEnrollmentAsync(Password,Code(s,secret),default);s.Clock.Next();
        Assert.NotEqual(Guid.Empty,await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s,secret),default));
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).BeginEnrollmentAsync(Password,default));
    }
    [Fact] public async Task IndependentReviewerCanRevokeButActiveOperatorCannotApproveOtherWork() {
        var s=await SetupAsync();var(id,_)=await Activate(s);
        await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ApproveAsync(id,true,Password,Code(s),default));
        s.Clock.Next();As(s,s.Reviewer);await Service(s).TerminateAsync(id,Password,Code(s),default);
        As(s,s.Owner);Assert.Null(await Service(s).ResolveModeAsync(default));
    }
    [Fact] public async Task AuditsCannotBeUpdatedOrDeletedThroughEf() {
        var s=await SetupAsync();await Service(s).StatusAsync(default);
        await using var db=fixture.NewContext();var log=await db.AuditLogs.FirstAsync(a=>a.UserId==s.Owner);log.ActionDescription="tampered";
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());db.Entry(log).State=EntityState.Unchanged;db.Remove(log);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>db.SaveChangesAsync());
    }
    [Fact] public async Task ConcurrentRequestsAndApprovalsHaveOnlyOneWinner() {
        var s=await SetupAsync();
        async Task<bool> Attempt(Func<Task> action) { try { await action();return true; } catch(EmergencyDeniedException){return false;} catch(EmergencyUnavailableException){return false;} }
        var requests=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>Attempt(async()=>{await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);})));Assert.Single(requests,x=>x);
        await using var db=fixture.NewContext();var request=await db.Set<EmergencyAccessSession>().SingleAsync(x=>x.UserId==s.Owner);
        As(s,s.Reviewer);var approvals=await Task.WhenAll(Enumerable.Range(0,2).Select(_=>Attempt(async()=>{await Service(s).ApproveAsync(request.Id,true,Password,Code(s),default);})));Assert.Single(approvals,x=>x);
    }
    [Fact] public async Task PendingAndApprovedWindowsExpireWithoutAnyFallback() {
        var s=await SetupAsync();var id=await Service(s).RequestAsync("Verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);
        s.Clock.At=s.Clock.At.AddMinutes(15);As(s,s.Reviewer);await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ApproveAsync(id,true,Password,Code(s),default));
        As(s,s.Owner);s.Clock.Next();id=await Service(s).RequestAsync("New verified incident",EmergencyTask.Diagnostics,Password,Code(s),default);
        As(s,s.Reviewer);s.Clock.Next();await Service(s).ApproveAsync(id,true,Password,Code(s),default);
        s.Clock.At=s.Clock.At.AddMinutes(5);As(s,s.Owner);await Assert.ThrowsAsync<EmergencyDeniedException>(()=>Service(s).ActivateAsync(id,Password,Code(s),default));
    }
    [Fact] public async Task AuditStorageFailureRollsBackStaffChangesAndDeniesRecovery() {
        var s=await SetupAsync();var(id,_)=await Activate(s);
        await using var db=fixture.NewContext();var target=await db.Users.SingleAsync(u=>u.Id==s.Staff);target.LockedAt=s.Clock.At;target.FailedLoginAttempts=5;await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER dbo.emergency_test_audit_failure ON dbo.audit_logs INSTEAD OF INSERT AS THROW 51190, 'Simulated audit unavailable', 1;");
        try { await Assert.ThrowsAsync<EmergencyUnavailableException>(()=>Service(s).UnlockAsync(id,s.Staff,default)); }
        finally { await db.Database.ExecuteSqlRawAsync("DROP TRIGGER dbo.emergency_test_audit_failure"); }
        var preserved=await fixture.GetUserAsync(s.Staff);Assert.NotNull(preserved.LockedAt);Assert.Equal(5,preserved.FailedLoginAttempts);
    }
}
