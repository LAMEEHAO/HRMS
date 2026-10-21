using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class AssetExitClearanceMigrationTests(SqlServerFixture fixture):IClassFixture<SqlServerFixture>
{
    private sealed class MigrationRequest:IHttpContextAccessor{public HttpContext? HttpContext{get;set;}}
    [Fact]
    public async Task Additive_schema_migration_requires_approval_creates_real_constraints_and_preserves_grants()
    {
        await using var db=fixture.NewContext();
        // These two empty tables belong exclusively to this disposable migration fixture.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.asset_exit_clearance_items; DROP TABLE dbo.asset_exit_clearances;");
        var parent=new Module{ModuleCode="ASSET_MANAGEMENT",ModuleName="Asset Management",ModuleType="GROUP",IsActive=true};db.Add(parent);await db.SaveChangesAsync();
        db.Add(new RoleModulePermission{ModuleId=parent.Id,RoleId=999,CompanyId=777,CanView=true});await db.SaveChangesAsync();
        var grants=await db.RoleModulePermissions.CountAsync();var users=await db.Users.CountAsync();var exits=await db.EmployeeExits.CountAsync();var audits=await db.AuditLogs.CountAsync();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/121_AssetExitClearance.sql"));
        await db.Database.OpenConnectionAsync();
        Assert.Equal(55600,(await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveAssetExitClearance',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        Assert.Single(await db.Modules.Where(m=>m.ModuleCode=="ASSET_EXIT_CLEARANCE").ToListAsync());
        Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());Assert.Equal(users,await db.Users.CountAsync());
        Assert.Equal(exits,await db.EmployeeExits.CountAsync());Assert.Equal(audits,await db.AuditLogs.CountAsync());
        Assert.Empty(await db.Set<AssetExitClearance>().ToListAsync());Assert.Empty(await db.Set<AssetExitClearanceItem>().ToListAsync());
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/122_VerifyAssetExitClearance.sql")));
        // Exercise the service against the real migration's enabled CHECK/FK constraints, not only EnsureCreated's model.
        var co=ModuleAuditTestSetup.Company();db.Add(co);await db.SaveChangesAsync();
        var admin=await ModuleAuditTestSetup.CreateAsync(db,co.Id,admin:true);
        var http=new MigrationRequest{HttpContext=new DefaultHttpContext{User=admin.User}};
        admin=ModuleAuditTestSetup.Services(db,admin.UserId,admin.RoleId,admin.User.FindFirstValue(ClaimTypes.Role)!,co.Id,http);
        var current=new CurrentCompanyContext(http);var service=new AssetExitClearanceService(db,admin.Navigation,http,current,new CompanyTimeService(db,current),new HrmsAuditWriter(db,http));
        var today=DateOnly.FromDateTime(DateTime.UtcNow);
        var employee=new Employee{CompanyId=co.Id,EmployeeNo="MigrationQA",FullName="Fictional migration employee",LastWorkingDate=today,IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(employee);await db.SaveChangesAsync();
        var exit=new EmployeeExit{EmployeeId=employee.Id,NoticeDate=today.AddDays(-2),LastWorkingDate=today,CreatedAt=DateTimeOffset.UtcNow};db.Add(exit);await db.SaveChangesAsync();
        var asset=new CompanyAsset{CompanyId=co.Id,Code="MIG-QA",Name="Migration fixture asset",Status="ASSIGNED",CreatedBy=admin.UserId,CreatedAt=DateTimeOffset.UtcNow};db.Add(asset);await db.SaveChangesAsync();
        var assignment=new AssetAssignment{AssetId=asset.Id,EmployeeId=employee.Id,AssignedDate=today.AddDays(-3),AssignedBy=admin.UserId,IssueCondition="Good"};db.Add(assignment);await db.SaveChangesAsync();
        async Task<AssetClearanceInput> Input()
        {
            var detail=await service.DetailAsync(exit.Id);var item=Assert.Single(detail.Items);
            return new(){ExitId=exit.Id,ExitVersion=Convert.ToBase64String(detail.Case.Exit.RowVersion),Version=detail.Case.Clearance==null?null:Convert.ToBase64String(detail.Case.Clearance.RowVersion),
                AssignmentId=assignment.Id,AssignmentVersion=Convert.ToBase64String(item.Assignment.RowVersion),AssetVersion=Convert.ToBase64String(item.Asset.RowVersion),Date=today,Condition="Screen damaged",Outcome="DAMAGED",Notes="Fixture authorized resolution"};
        }
        await service.SaveAsync("start",await Input());await service.SaveAsync("return",await Input());
        await service.SaveAsync("resolve",await Input());await service.SaveAsync("complete",await Input());
        Assert.Equal("COMPLETED",(await service.DetailAsync(exit.Id)).Status);
        await service.SaveAsync("reopen",await Input());
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/122_VerifyAssetExitClearance.sql")));
        var menu=await db.Modules.SingleAsync(m=>m.ModuleCode=="ASSET_EXIT_CLEARANCE");menu.DeletedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        Assert.Equal(55605,(await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());
    }
}
