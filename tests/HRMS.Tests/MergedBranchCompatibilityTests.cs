using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Pages.Leave.LeaveSetup;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;
public sealed class MergedBranchCompatibilityTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static async Task Script(HrmsLogin.Data.HrmsDbContext db,string file)
    {
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database",file));
        foreach(var batch in Regex.Split(sql,@"^\s*GO\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase).Where(x=>!string.IsNullOrWhiteSpace(x)))
            await db.Database.ExecuteSqlRawAsync(batch);
    }
    private static async Task<decimal> Entitlement(HrmsLogin.Data.HrmsDbContext db,long employee,int type)
    {
        await using var cmd=db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText="EXEC dbo.usp_GetLeaveEntitlement @EmployeeId=@e,@LeaveTypeId=@t,@Year=2026";
        var e=cmd.CreateParameter();e.ParameterName="@e";e.Value=employee;cmd.Parameters.Add(e);
        var t=cmd.CreateParameter();t.ParameterName="@t";t.Value=type;cmd.Parameters.Add(t);
        await using var reader=await cmd.ExecuteReaderAsync();await reader.ReadAsync();
        return reader.GetDecimal(reader.GetOrdinal("EntitlementDays"));
    }
    [Fact]
    public async Task Rule_changes_deny_users_without_saved_edit_rights_before_accessing_records()
    {
        await using var db=fixture.NewContext();
        var page=new LeaveSetupModel(db,null!,null!,null!);
        Assert.IsType<ForbidResult>(await page.OnPostSaveRuleAsync(1,0,0,null,null,null,10,null,true));
        Assert.IsType<ForbidResult>(await page.OnPostDeleteRuleAsync(1,1));
    }
    [Fact]
    public async Task Merged_setup_replays_and_entitlements_use_editor_rules_with_legacy_tier_fallback()
    {
        await using var db=fixture.NewContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveMergedBranchSetup',@value=1; CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY);");
        db.Modules.Add(new(){ModuleCode="ACCOUNTING",ModuleName="Accounting",ModuleType="GROUP",IsActive=true,CreatedAt=DateTimeOffset.UtcNow});
        db.Modules.Add(new(){ModuleCode="LEGACY_ACC_DO",ModuleName="Existing delivery orders",ModuleType="PAGE",RouteSlug="acc-delivery-orders",IsActive=true,CreatedAt=DateTimeOffset.UtcNow});
        var c=new Company{CompanyCode="MERGE",CompanyName="Merge verification",IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(c);await db.SaveChangesAsync();
        var e=new Employee{CompanyId=c.Id,EmployeeNo="CHECK",FullName="Compatibility employee",DateOfJoining=new(2020,1,1),IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(e);
        var t=new LeaveType{CompanyId=c.Id,Name="Compatibility leave",DefaultDays=12,IsPaid=true,IsActive=true,AccrualMethod="Upfront"};db.Add(t);await db.SaveChangesAsync();
        db.LeaveEntitlementTiers.Add(new(){LeaveTypeID=t.LeaveTypeID,MinYearsOfService=0,Days=14});await db.SaveChangesAsync();
        for(var i=0;i<2;i++){
            await Script(db,"Leave/143_LeaveAccrualTransactions.sql");
            await Script(db,"Leave/179_MergedLeaveAccountingCompatibility.sql");
            await Script(db,"Leave/181_LeaveCarryForwardElections.sql");
            await Script(db,"Leave/StoredProcedures/Leave/EntitledLeavesCalcRules.sql");
            await Script(db,"Leave/StoredProcedures/Leave/03_LeaveBalanceProcedures.sql");
            await Script(db,"Accounting/AccountingV2.sql");
            await Script(db,"Leave/180_VerifyMergedLeaveAccountingCompatibility.sql");
        }
        foreach(var p in new[]{"usp_GetLeaveEntitlement","usp_EnsureLeaveBalances","usp_GetLeaveBalances","usp_AdjustLeaveBalance"})
            await db.Database.ExecuteSqlInterpolatedAsync($"EXEC sys.sp_refreshsqlmodule {"dbo."+p}");
        var svc=new HrmsLogin.Services.LeaveBalanceService(db,new HrmsLogin.Services.LeaveYearService(db));
        Assert.Equal(14,await Entitlement(db,e.Id,t.LeaveTypeID));
        db.LeaveEntitlementRules.Add(new(){LeaveTypeID=t.LeaveTypeID,MinYearsService=0,Days=20,IsActive=true});await db.SaveChangesAsync();
        Assert.Equal(20,await Entitlement(db,e.Id,t.LeaveTypeID));
        await svc.EnsureBalancesAsync(e.Id,2026);
        Assert.NotEmpty(await svc.GetBalancesAsync(e.Id,2026));

        t.CarryForwardAllowed = true;
        t.MaxCarryForwardDays = 5;
        var previous = await db.LeaveBalances.SingleAsync(b => b.EmployeeID == e.Id && b.Year == 2026);
        previous.TotalDays = 12;
        previous.UsedDays = 4;
        db.FiscalYearSettings.Add(new FiscalYearSetting
        {
            CompanyId = c.Id,
            CarryElectionEnabled = true,
            CarryDefaultChoice = "Forfeit"
        });
        await db.SaveChangesAsync();

        await svc.EnsureBalancesAsync(e.Id, 2027);
        var next = await db.LeaveBalances.SingleAsync(b => b.EmployeeID == e.Id && b.Year == 2027);
        Assert.Equal(0, next.CarriedForwardDays);
        Assert.Equal(8, next.ForfeitedDays);

        var election = new LeaveCarryForwardElection
        {
            CompanyId = c.Id,
            EmployeeId = e.Id,
            LeaveTypeId = t.LeaveTypeID,
            FromYear = 2026,
            Choice = "Carry",
            ElectedAt = DateTime.UtcNow,
            UnusedDays = 8,
            CapDays = 5
        };
        db.LeaveCarryForwardElections.Add(election);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.usp_RecalculateCarryForward @Year = {2027}, @CompanyId = {c.Id}, @EmployeeId = {e.Id}");
        await db.Entry(next).ReloadAsync();
        Assert.Equal(5, next.CarriedForwardDays);
        Assert.Equal(3, next.ForfeitedDays);

        election.Choice = "Forfeit";
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.usp_RecalculateCarryForward @Year = {2027}, @CompanyId = {c.Id}, @EmployeeId = {e.Id}");
        await db.Entry(next).ReloadAsync();
        Assert.Equal(0, next.CarriedForwardDays);
        Assert.Equal(8, next.ForfeitedDays);
        Assert.Equal(1,await db.Modules.CountAsync(x=>x.RouteSlug=="acc-delivery-orders"));
        Assert.True(await db.Modules.AnyAsync(x=>x.ModuleCode=="LEGACY_ACC_DO"));
        Assert.Equal(1,await db.Employees.CountAsync(x=>x.Id==e.Id));
    }
}
