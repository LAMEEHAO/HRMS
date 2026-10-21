using System.Text.Json;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class AssetExitClearanceTests(SqlServerFixture fixture):IClassFixture<SqlServerFixture>
{
    private sealed record Scenario(HrmsDbContext Db,ModuleAuditTestSetup.Bundle Admin,AssetExitClearanceService Service,
        long Company,long Employee,long Exit,long Assignment,long Asset);

    private async Task<Scenario> SetupAsync()
    {
        var db=fixture.NewContext();var co=ModuleAuditTestSetup.Company();db.Add(co);await db.SaveChangesAsync();
        var admin=Stable(db,await ModuleAuditTestSetup.CreateAsync(db,co.Id,admin:true));
        var parent=await db.Modules.SingleAsync(m=>m.ModuleCode=="ASSET_MANAGEMENT");
        if(!await db.Modules.AnyAsync(m=>m.RouteSlug==AssetExitClearanceService.Slug))
            db.Add(new Module{ModuleCode="ASSET_EXIT_CLEARANCE",ModuleName="Exit Clearance",RouteSlug=AssetExitClearanceService.Slug,ParentModuleId=parent.Id,
                SupportsCreate=true,SupportsEdit=true,SupportsApprove=true,IsActive=true});
        if(!await db.Modules.AnyAsync(m=>m.RouteSlug=="asset-assignments"))db.Add(new Module{ModuleCode="ASSET_ASSIGNMENTS",ModuleName="Assignments",RouteSlug="asset-assignments",ParentModuleId=parent.Id,SupportsCreate=true,SupportsEdit=true,IsActive=true});
        var today=DateOnly.FromDateTime(DateTime.UtcNow);
        var employee=new Employee{CompanyId=co.Id,EmployeeNo=Guid.NewGuid().ToString("N")[..10],FullName="Fictional departing employee",IsActive=true,DateOfJoining=today.AddYears(-1),LastWorkingDate=today.AddDays(5),CreatedAt=DateTimeOffset.UtcNow};
        db.Add(employee);await db.SaveChangesAsync();
        var exit=new EmployeeExit{EmployeeId=employee.Id,NoticeDate=today.AddDays(-2),LastWorkingDate=employee.LastWorkingDate,CreatedAt=DateTimeOffset.UtcNow};
        var category=new AssetCategory{CompanyId=co.Id,Name="Fixture equipment",CreatedAt=DateTimeOffset.UtcNow};db.AddRange(exit,category);await db.SaveChangesAsync();
        var asset=new CompanyAsset{CompanyId=co.Id,CategoryId=category.Id,Code=Guid.NewGuid().ToString("N"),Name="Fixture laptop",Status="ASSIGNED",CreatedBy=admin.UserId,CreatedAt=DateTimeOffset.UtcNow};db.Add(asset);await db.SaveChangesAsync();
        var assignment=new AssetAssignment{AssetId=asset.Id,EmployeeId=employee.Id,AssignedDate=today.AddDays(-10),IssueCondition="Good with charger",AssignedBy=admin.UserId};db.Add(assignment);await db.SaveChangesAsync();
        return new(db,admin,Service(db,admin),co.Id,employee.Id,exit.Id,assignment.Id,asset.Id);
    }
    private static AssetExitClearanceService Service(HrmsDbContext db,ModuleAuditTestSetup.Bundle b)
    {
        b=Stable(db,b);
        var current=new CurrentCompanyContext(b.Http);
        return new(db,b.Navigation,b.Http,current,new CompanyTimeService(db,current),new HrmsAuditWriter(db,b.Http));
    }
    // No server request exists in service tests. Keep a request-local principal without AsyncLocal context flow.
    private sealed class FixtureRequest:IHttpContextAccessor { public HttpContext? HttpContext {get;set;} }
    private static ModuleAuditTestSetup.Bundle Stable(HrmsDbContext db,ModuleAuditTestSetup.Bundle b)=>ModuleAuditTestSetup.Services(db,b.UserId,b.RoleId,
        b.User.FindFirstValue(ClaimTypes.Role)!,long.Parse(b.User.FindFirstValue(CompanyClaims.CompanyId)!),
        new FixtureRequest{HttpContext=new DefaultHttpContext{User=b.User}},b.Signal);
    private static async Task<AssetClearanceInput> Input(Scenario s,long? assignment=null)
    {
        var detail=await s.Service.DetailAsync(s.Exit);var item=detail.Items.SingleOrDefault(i=>i.Assignment.Id==(assignment??s.Assignment));
        return new(){ExitId=s.Exit,Version=B64(detail.Case.Clearance?.RowVersion),ExitVersion=B64(detail.Case.Exit.RowVersion),
            AssignmentId=item?.Assignment.Id??0,AssignmentVersion=B64(item?.Assignment.RowVersion),AssetVersion=B64(item?.Asset.RowVersion),
            Date=DateOnly.FromDateTime(DateTime.UtcNow),Condition="Good, charger received",Notes="Fixture resolution only"};
    }
    private static string? B64(byte[]? bytes)=>bytes==null?null:Convert.ToBase64String(bytes);

    [Fact]
    public async Task Physical_return_completion_reopen_and_audit_reuse_existing_records_without_payroll_changes()
    {
        var s=await SetupAsync();await using var db=s.Db;
        var employeeBefore=JsonSerializer.Serialize(await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==s.Employee));
        var payrollBefore=await db.Set<EmployeeSalaryHistory>().CountAsync();
        await s.Service.SaveAsync("start",await Input(s));
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("start",await Input(s)));
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
        await s.Service.SaveAsync("return",await Input(s));
        var assignment=await db.Set<AssetAssignment>().AsNoTracking().SingleAsync(a=>a.Id==s.Assignment);
        Assert.NotNull(assignment.ReturnDate);Assert.Equal(s.Admin.UserId,assignment.ReceivedBy);
        Assert.Equal("AVAILABLE",(await db.Set<CompanyAsset>().AsNoTracking().SingleAsync(a=>a.Id==s.Asset)).Status);
        await s.Service.SaveAsync("complete",await Input(s));var detail=await s.Service.DetailAsync(s.Exit);
        Assert.Equal("COMPLETED",detail.Status);Assert.Equal(s.Admin.UserId,detail.Case.Clearance!.CompletedBy);
        Assert.Single(await db.Set<AssetAssignment>().Where(a=>a.AssetId==s.Asset).ToListAsync());
        Assert.Equal(employeeBefore,JsonSerializer.Serialize(await db.Employees.AsNoTracking().SingleAsync(e=>e.Id==s.Employee)));
        Assert.Equal(payrollBefore,await db.Set<EmployeeSalaryHistory>().CountAsync());
        var logs=await db.AuditLogs.AsNoTracking().Where(l=>l.CompanyId==s.Company).ToListAsync();
        Assert.Equal(4,logs.Count);Assert.All(logs,l=>{Assert.Equal(s.Admin.UserId,l.UserId);Assert.Equal(s.Company,l.CompanyId);});
        Assert.Single(logs,l=>l.EntityType=="Asset");Assert.Single(logs,l=>l.EntityType=="AssetExitClearanceItem");
        Assert.Equal(2,logs.Count(l=>l.EntityType=="AssetExitClearance"));
        await s.Service.SaveAsync("reopen",await Input(s));Assert.Equal("OPEN",(await s.Service.DetailAsync(s.Exit)).Status);
    }

    [Fact]
    public async Task Missing_requires_approval_and_never_fabricates_return_or_salary_deduction()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));
        var bad=await Input(s);bad.Notes=" ";await Assert.ThrowsAsync<AssetRuleException>(()=>s.Service.SaveAsync("missing",bad));
        await s.Service.SaveAsync("missing",await Input(s));
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
        await s.Service.SaveAsync("waive",await Input(s));await s.Service.SaveAsync("complete",await Input(s));
        Assert.Equal("WAIVED",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
        var assignment=await db.Set<AssetAssignment>().AsNoTracking().SingleAsync(a=>a.Id==s.Assignment);
        Assert.Null(assignment.ReturnDate);Assert.Null(assignment.ReceivedBy);Assert.Null(assignment.ReturnCondition);
        Assert.Equal("LOST",(await db.Set<CompanyAsset>().AsNoTracking().SingleAsync(a=>a.Id==s.Asset)).Status);
        await s.Service.SaveAsync("reopen",await Input(s));await s.Service.SaveAsync("return",await Input(s));
        Assert.Equal("RETURNED",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
    }

    [Fact]
    public async Task Damaged_returns_need_resolution_and_invalid_dates_or_versions_roll_back()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));
        var stale=await Input(s);stale.Version=Convert.ToBase64String(new byte[8]);
        await Assert.ThrowsAsync<AssetRuleException>(()=>s.Service.SaveAsync("return",stale));
        var future=await Input(s);future.Date=future.Date.AddDays(2);await Assert.ThrowsAsync<AssetRuleException>(()=>s.Service.SaveAsync("return",future));
        var lost=await Input(s);lost.Outcome="LOST";await Assert.ThrowsAsync<AssetRuleException>(()=>s.Service.SaveAsync("return",lost));
        var input=await Input(s);input.Outcome="DAMAGED";await s.Service.SaveAsync("return",input);
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
        await s.Service.SaveAsync("resolve",await Input(s));await s.Service.SaveAsync("complete",await Input(s));
        Assert.Equal("RESOLVED",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
        Assert.Equal("DAMAGED",(await db.Set<CompanyAsset>().AsNoTracking().SingleAsync(a=>a.Id==s.Asset)).Status);
    }

    [Fact]
    public async Task Server_permissions_company_boundaries_lockout_and_self_clearance_are_enforced()
    {
        var s=await SetupAsync();await using var db=s.Db;var input=await Input(s);
        var denied=await ModuleAuditTestSetup.CreateAsync(db,s.Company);var deniedService=Service(db,denied);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>deniedService.DetailAsync(s.Exit));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>deniedService.SaveAsync("start",input));
        await ModuleAuditTestSetup.Grant(db,denied,AssetExitClearanceService.Slug,s.Company);
        await deniedService.DetailAsync(s.Exit);await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>deniedService.SaveAsync("start",input));
        var module=await db.Modules.SingleAsync(m=>m.RouteSlug==AssetExitClearanceService.Slug);module.DataScope="SELF";await db.SaveChangesAsync();denied.Signal.Invalidate();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>Service(db,denied).DetailAsync(s.Exit));module.DataScope="COMPANY";await db.SaveChangesAsync();
        var foreign=ModuleAuditTestSetup.Company();db.Add(foreign);await db.SaveChangesAsync();
        var foreignAdmin=await ModuleAuditTestSetup.CreateAsync(db,foreign.Id,admin:true);
        await Assert.ThrowsAsync<AssetRuleException>(()=>Service(db,foreignAdmin).DetailAsync(s.Exit));
        var adminUser=await db.Users.SingleAsync(u=>u.Id==s.Admin.UserId);adminUser.EmployeeId=s.Employee;await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AssetRuleException>(()=>s.Service.SaveAsync("start",input));
        adminUser=await db.Users.SingleAsync(u=>u.Id==s.Admin.UserId);adminUser.LockedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>s.Service.SaveAsync("start",input));
        Assert.False(await db.Set<AssetExitClearance>().AnyAsync(c=>c.EmployeeExitId==s.Exit));
    }

    [Fact]
    public async Task Late_assignments_block_completion_and_completed_clearance_blocks_new_issue_until_reopened()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));await s.Service.SaveAsync("return",await Input(s));
        var extra=new CompanyAsset{CompanyId=s.Company,Code=Guid.NewGuid().ToString("N"),Name="Late phone",Status="ASSIGNED",CreatedBy=s.Admin.UserId,CreatedAt=DateTimeOffset.UtcNow};db.Add(extra);await db.SaveChangesAsync();
        var assigned=new AssetAssignment{AssetId=extra.Id,EmployeeId=s.Employee,AssignedBy=s.Admin.UserId,AssignedDate=DateOnly.FromDateTime(DateTime.UtcNow),IssueCondition="Good"};db.Add(assigned);await db.SaveChangesAsync();
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
        await s.Service.SaveAsync("return",await Input(s,assigned.Id));await s.Service.SaveAsync("complete",await Input(s));
        var current=new CurrentCompanyContext(s.Admin.Http);var normal=new AssetService(db,s.Admin.Navigation,s.Admin.Http,current,new CompanyTimeService(db,current));
        var available=await db.Set<CompanyAsset>().AsNoTracking().SingleAsync(a=>a.Id==s.Asset);
        var assign=new AssetInput{Id=s.Asset,RowVersion=B64(available.RowVersion),EmployeeId=s.Employee,Date=DateOnly.FromDateTime(DateTime.UtcNow),Condition="Good"};
        await Assert.ThrowsAsync<AssetRuleException>(()=>normal.SaveAsync("asset-assignments","assign",assign,default));
        await s.Service.SaveAsync("reopen",await Input(s));await normal.SaveAsync("asset-assignments","assign",assign,default);
        Assert.Contains((await s.Service.DetailAsync(s.Exit)).Items,i=>i.Assignment.AssetId==s.Asset && i.Outstanding);
    }

    [Fact]
    public async Task Cancellation_rehire_and_changed_exit_preserve_history_without_attaching_new_employment_assets()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));await s.Service.SaveAsync("return",await Input(s));await s.Service.SaveAsync("complete",await Input(s));
        var exit=await db.Set<EmployeeExit>().SingleAsync(x=>x.Id==s.Exit);exit.LastWorkingDate=exit.LastWorkingDate!.Value.AddDays(1);await db.SaveChangesAsync();
        Assert.True((await s.Service.DetailAsync(s.Exit)).NeedsReview);
        var employee=await db.Employees.SingleAsync(e=>e.Id==s.Employee);employee.LastWorkingDate=exit.LastWorkingDate;await db.SaveChangesAsync();
        await s.Service.SaveAsync("reopen",await Input(s));
        exit=await db.Set<EmployeeExit>().SingleAsync(x=>x.Id==s.Exit);exit.DeletedAt=DateTimeOffset.UtcNow;employee=await db.Employees.SingleAsync(e=>e.Id==s.Employee);employee.LastWorkingDate=null;await db.SaveChangesAsync();
        var cancelled=await s.Service.DetailAsync(s.Exit);Assert.False(cancelled.CurrentExit);Assert.Single(cancelled.Items);
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
    }

    [Fact]
    public async Task Normal_asset_returns_are_recognized_and_unrelated_company_assets_cannot_be_cleared()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));
        var current=new CurrentCompanyContext(s.Admin.Http);var normal=new AssetService(db,s.Admin.Navigation,s.Admin.Http,current,new CompanyTimeService(db,current));
        var input=await Input(s);
        await normal.SaveAsync("asset-assignments","return",new AssetInput{Id=s.Asset,RowVersion=input.AssetVersion,Date=input.Date,Condition="Good",Outcome="AVAILABLE"},default);
        await s.Service.SaveAsync("complete",await Input(s));Assert.Equal("COMPLETED",(await s.Service.DetailAsync(s.Exit)).Status);
        // A later change to a returned asset must not rewrite this employee's recorded condition.
        var returnedAsset=await db.Set<CompanyAsset>().SingleAsync(a=>a.Id==s.Asset);returnedAsset.Status="DAMAGED";await db.SaveChangesAsync();
        Assert.Equal("RETURNED",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
        await s.Service.SaveAsync("reopen",await Input(s));
        var co=ModuleAuditTestSetup.Company();db.Add(co);await db.SaveChangesAsync();
        var foreignAsset=new CompanyAsset{CompanyId=co.Id,Code=Guid.NewGuid().ToString("N"),Name="Other company's property",Status="ASSIGNED",CreatedBy=s.Admin.UserId,CreatedAt=DateTimeOffset.UtcNow};db.Add(foreignAsset);await db.SaveChangesAsync();
        var foreignAssignment=new AssetAssignment{AssetId=foreignAsset.Id,EmployeeId=s.Employee,AssignedBy=s.Admin.UserId,AssignedDate=input.Date,IssueCondition="Good"};db.Add(foreignAssignment);await db.SaveChangesAsync();
        var detail=await s.Service.DetailAsync(s.Exit);Assert.True(detail.ForeignAssets);Assert.DoesNotContain(detail.Items,i=>i.Asset.Id==foreignAsset.Id);
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
        var tampered=await Input(s);tampered.AssignmentId=foreignAssignment.Id;await Assert.ThrowsAsync<AssetRuleException>(()=>s.Service.SaveAsync("return",tampered));
    }

    [Fact]
    public async Task Edit_only_staff_can_receive_but_cannot_approve_or_forge_actions_and_duplicate_posts_are_rejected()
    {
        var s=await SetupAsync();await using var db=s.Db;
        var staff=Stable(db,await ModuleAuditTestSetup.CreateAsync(db,s.Company));await ModuleAuditTestSetup.Grant(db,staff,AssetExitClearanceService.Slug,s.Company);
        var grant=await db.RoleModulePermissions.SingleAsync(p=>p.RoleId==staff.RoleId);grant.CanEdit=true;await db.SaveChangesAsync();staff.Signal.Invalidate();
        var service=Service(db,staff);await s.Service.SaveAsync("start",await Input(s));
        var input=await Input(s);await service.SaveAsync("missing",input);
        await Assert.ThrowsAsync<AssetRuleException>(()=>service.SaveAsync("missing",input));
        var fresh=await Input(s);await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.SaveAsync("waive",fresh));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.SaveAsync("complete",fresh));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.SaveAsync("grant-admin",fresh));
        await s.Service.SaveAsync("waive",fresh);
        Assert.Equal("WAIVED",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
    }

    [Fact]
    public async Task Concurrent_completion_commits_once_and_keeps_a_single_completion_event()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));await s.Service.SaveAsync("return",await Input(s));
        var input=await Input(s);await using var second=fixture.NewContext();var other=Service(second,s.Admin);
        static async Task<bool> Complete(AssetExitClearanceService service,AssetClearanceInput input)
        {try{await service.SaveAsync("complete",input);return true;}catch(AssetRuleException){return false;}}
        var results=await Task.WhenAll(Complete(s.Service,input),Complete(other,input));Assert.Single(results,r=>r);
        Assert.Equal("COMPLETED",(await s.Service.DetailAsync(s.Exit)).Status);
        Assert.Single(await db.AuditLogs.AsNoTracking().Where(l=>l.CompanyId==s.Company && l.EntityType=="AssetExitClearance" && l.ActionDescription=="Exit clearance: complete").ToListAsync());
    }

    private sealed class FailedAudit:IHrmsAuditWriter
    {
        public void Record(string type,AuditAction action,long id,string description,object metadata)=>throw new InvalidOperationException("Simulated audit failure");
        public void RecordChanges(string type,AuditAction action,long id,string description,string? section,IReadOnlyList<AuditChange> changes)=>throw new InvalidOperationException("Simulated audit failure");
    }
    [Fact]
    public async Task Audit_failure_rolls_back_custody_and_review_changes()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));var input=await Input(s);
        var current=new CurrentCompanyContext(s.Admin.Http);var broken=new AssetExitClearanceService(db,s.Admin.Navigation,s.Admin.Http,current,new CompanyTimeService(db,current),new FailedAudit());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>broken.SaveAsync("return",input));
        var detail=await s.Service.DetailAsync(s.Exit);Assert.Equal("OPEN",detail.Status);Assert.Equal("PENDING",Assert.Single(detail.Items).State);
        Assert.Null(detail.Items[0].Assignment.ReturnDate);Assert.Equal("ASSIGNED",detail.Items[0].Asset.Status);
        Assert.Single(await db.AuditLogs.AsNoTracking().Where(l=>l.CompanyId==s.Company).ToListAsync());
    }

    [Fact]
    public async Task Zero_asset_departure_can_be_completed_without_creating_fake_returns()
    {
        var s=await SetupAsync();await using var db=s.Db;
        var assignment=await db.Set<AssetAssignment>().SingleAsync(a=>a.Id==s.Assignment);
        assignment.ReturnDate=DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3);assignment.ReturnCondition="Previously returned";assignment.ReceivedBy=s.Admin.UserId;
        var asset=await db.Set<CompanyAsset>().SingleAsync(a=>a.Id==s.Asset);asset.Status="AVAILABLE";await db.SaveChangesAsync();
        Assert.Empty((await s.Service.DetailAsync(s.Exit)).Items);
        await s.Service.SaveAsync("start",await Input(s));await s.Service.SaveAsync("complete",await Input(s));
        var detail=await s.Service.DetailAsync(s.Exit);Assert.Equal("COMPLETED",detail.Status);Assert.Empty(detail.Items);
        Assert.False(await db.Set<AssetExitClearanceItem>().AnyAsync(i=>i.ClearanceId==detail.Case.Clearance!.Id));
    }

    [Fact]
    public async Task Legacy_lost_return_cannot_bypass_missing_exception_approval()
    {
        var s=await SetupAsync();await using var db=s.Db;await s.Service.SaveAsync("start",await Input(s));
        var current=new CurrentCompanyContext(s.Admin.Http);var normal=new AssetService(db,s.Admin.Navigation,s.Admin.Http,current,new CompanyTimeService(db,current));
        var input=await Input(s);await normal.SaveAsync("asset-assignments","return",new AssetInput{Id=s.Asset,RowVersion=input.AssetVersion,Date=input.Date,Condition="Reported missing",Outcome="LOST"},default);
        Assert.Equal("MISSING",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
        await Assert.ThrowsAsync<AssetRuleException>(async()=>await s.Service.SaveAsync("complete",await Input(s)));
        await s.Service.SaveAsync("waive",await Input(s));await s.Service.SaveAsync("complete",await Input(s));
        Assert.Equal("WAIVED",Assert.Single((await s.Service.DetailAsync(s.Exit)).Items).State);
    }
}
