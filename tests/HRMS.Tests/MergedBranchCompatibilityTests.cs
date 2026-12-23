using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Pages.Accounting;
using HrmsLogin.Pages.Leave.LeaveSetup;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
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
    [Theory]
    [InlineData(AccDocTypes.PurchaseOrder, "Issued", "receive", "Received", "Record goods received")]
    [InlineData(AccDocTypes.SalesOrder, "Draft", "confirm", "Confirmed", "Create delivery order")]
    [InlineData(AccDocTypes.VendorBill, "Draft", "post", "Posted", null)]
    [InlineData(AccDocTypes.SalesInvoice, "Draft", "issue", "Issued", null)]
    public async Task Accounting_transitions_leave_stock_movements_to_explicit_actions(
        string docType, string originalStatus, string action, string finalStatus, string? guidance)
    {
        await using var db = fixture.NewContext();
        var company = new Company
        {
            CompanyCode = "ACC" + Guid.NewGuid().ToString("N")[..8],
            CompanyName = "Accounting regression fixture", IsActive = true
        };
        db.Add(company);
        await db.SaveChangesAsync();
        var contact = new AccContact { CompanyId = company.Id, Name = "Test contact", IsCustomer = true, IsSupplier = true };
        var item = new AccItem { CompanyId = company.Id, Code = "ITEM", Name = "Test stock item", TracksStock = true };
        db.AddRange(contact, item);
        await db.SaveChangesAsync();
        var document = new AccDocument
        {
            CompanyId = company.Id, DocType = docType, DocNo = "TEST-001", ContactId = contact.Id,
            Status = originalStatus, Total = 100m,
            Lines = [new() { ItemId = item.Id, LineNumber = 1, Description = item.Name, Quantity = 1m, UnitPrice = 100m }]
        };
        db.Add(document);
        await db.SaveChangesAsync();

        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new(ClaimTypes.Role, "HR_MANAGER"), new(CompanyClaims.CompanyId, company.Id.ToString())],
                "accounting-fixture"))
        };
        var context = new CurrentCompanyContext(new HttpContextAccessor { HttpContext = http });
        var page = new DocumentModel(db, context, null!, null!, NullLogger<DocumentModel>.Instance)
        {
            Id = document.Id,
            PageContext = new PageContext { HttpContext = http }
        };

        Assert.IsType<RedirectToPageResult>(await page.OnPostTransitionAsync(action, null));
        Assert.True(page.IsSuccess);
        if (guidance != null)
            Assert.Contains(guidance, page.Message);
        Assert.Equal(finalStatus, (await db.AccDocuments.AsNoTracking().SingleAsync(d => d.Id == document.Id)).Status);
        Assert.False(await db.AccStockDocuments.AnyAsync(d => d.CompanyId == company.Id));
        Assert.False(await db.AccStockMovements.AnyAsync(m => m.CompanyId == company.Id));
    }

    [Fact]
    public async Task Rule_changes_deny_users_without_saved_edit_rights_before_accessing_records()
    {
        await using var db=fixture.NewContext();
        var page=new LeaveSetupModel(db,null!,null!,null!,new LeaveYearService(db));
        Assert.IsType<ForbidResult>(await page.OnPostSaveRuleAsync(1,0,0,null,null,null,10,null,true));
        Assert.IsType<ForbidResult>(await page.OnPostDeleteRuleAsync(1,1));
    }
    [Fact]
    public async Task Merged_setup_replays_and_entitlements_use_editor_rules_and_leave_type_defaults()
    {
        await using var db=fixture.NewContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveMergedBranchSetup',@value=1; CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY);");
        db.Modules.Add(new(){ModuleCode="ACCOUNTING",ModuleName="Accounting",ModuleType="GROUP",IsActive=true,CreatedAt=DateTimeOffset.UtcNow});
        db.Modules.Add(new(){ModuleCode="LEGACY_ACC_DO",ModuleName="Existing delivery orders",ModuleType="PAGE",RouteSlug="acc-delivery-orders",IsActive=true,CreatedAt=DateTimeOffset.UtcNow});
        var c=new Company{CompanyCode="MERGE",CompanyName="Merge verification",IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(c);await db.SaveChangesAsync();
        var e=new Employee{CompanyId=c.Id,EmployeeNo="CHECK",FullName="Compatibility employee",DateOfJoining=new(2020,1,1),IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(e);
        var t=new LeaveType{CompanyId=c.Id,Name="Compatibility leave",DefaultDays=12,IsPaid=true,IsActive=true,AccrualMethod="Upfront"};db.Add(t);await db.SaveChangesAsync();
        // The historical compatibility migration still reads this table. The current calculation view ignores it.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.LeaveEntitlementTiers (
                Id int IDENTITY PRIMARY KEY, LeaveTypeID int NOT NULL,
                MinYearsOfService int NOT NULL, Days decimal(18,2) NOT NULL);
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.LeaveEntitlementTiers (LeaveTypeID, MinYearsOfService, Days)
            VALUES ({t.LeaveTypeID}, 0, 14);
            """);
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
        Assert.Equal(12,await Entitlement(db,e.Id,t.LeaveTypeID));
        db.LeaveEntitlementRules.Add(new(){LeaveTypeID=t.LeaveTypeID,MinYearsService=0,Days=20,IsActive=true});await db.SaveChangesAsync();
        Assert.Equal(20,await Entitlement(db,e.Id,t.LeaveTypeID));
        await svc.EnsureBalancesAsync(e.Id,2026);
        Assert.NotEmpty(await svc.GetBalancesAsync(e.Id,2026));

        var monthly = new LeaveType
        {
            CompanyId = c.Id, Name = "Monthly accrual verification", DefaultDays = 12,
            IsPaid = true, IsActive = true, AccrualMethod = LeaveAccrualMethod.Monthly
        };
        db.LeaveTypes.Add(monthly);
        await db.SaveChangesAsync();
        for (var replay = 0; replay < 2; replay++)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_EnsureLeaveBalances @Year = {2021}, @EmployeeId = {e.Id}, @CompanyId = {c.Id}");
            var balance = await db.LeaveBalances.AsNoTracking().SingleAsync(b =>
                b.EmployeeID == e.Id && b.LeaveTypeID == monthly.LeaveTypeID && b.Year == 2021);
            Assert.Equal(12m, balance.TotalDays);
        }

        t.CarryForwardAllowed = true;
        t.MaxCarryForwardDays = 5;
        var previous = await db.LeaveBalances.SingleAsync(b => b.EmployeeID == e.Id && b.LeaveTypeID == t.LeaveTypeID && b.Year == 2026);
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
        var next = await db.LeaveBalances.SingleAsync(b => b.EmployeeID == e.Id && b.LeaveTypeID == t.LeaveTypeID && b.Year == 2027);
        Assert.Equal(0, next.CarriedForwardDays);
        Assert.Equal(8, next.ForfeitedDays);
        var originalTotal = next.TotalDays;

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
        Assert.Equal(originalTotal + 5m, next.TotalDays);

        election.Choice = "Forfeit";
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"EXEC dbo.usp_RecalculateCarryForward @Year = {2027}, @CompanyId = {c.Id}, @EmployeeId = {e.Id}");
        await db.Entry(next).ReloadAsync();
        Assert.Equal(0, next.CarriedForwardDays);
        Assert.Equal(8, next.ForfeitedDays);
        Assert.Equal(originalTotal, next.TotalDays);
        Assert.Equal(1,await db.Modules.CountAsync(x=>x.RouteSlug=="acc-delivery-orders"));
        Assert.True(await db.Modules.AnyAsync(x=>x.ModuleCode=="LEGACY_ACC_DO"));
        Assert.Equal(1,await db.Employees.CountAsync(x=>x.Id==e.Id));
    }
}
