using HrmsLogin.Models;
using HrmsLogin.Models.EmployeeDetails;
using HrmsLogin.Services;
using HrmsLogin.Pages.Payroll;
using HrmsLogin.Pages.Payroll.StatutoryPayments;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace HRMS.Tests;
public sealed partial class LeavePayrollMergeTests
{
    [Fact]
    public void Pcb_calculation_uses_the_configured_minimum_and_rounding_unit()
    {
        var calculator = new PcbCalculator();
        Assert.Equal(0m, calculator.Calculate(new PcbInput
        {
            IsResident = false,
            GrossNormal = 42m,
            MinimumAmount = 15m,
            RoundingUnit = 0.50m
        }).TotalMtd);
        Assert.Equal(13m, calculator.Calculate(new PcbInput
        {
            IsResident = false,
            GrossNormal = 42m,
            MinimumAmount = 5m,
            RoundingUnit = 0.50m
        }).TotalMtd);
    }

    private static PayrollRunModel RunPage(HrmsLogin.Data.HrmsDbContext db,long company,INavigationPermissionService? navigation=null)
    {
        var http=Context();
        var audit=new HrmsAuditWriter(db,new HttpContextAccessor{HttpContext=http});
        return new(db,null!,null!,null!,new CompanyScope(company),audit,navigation)
        {PageContext=new PageContext{HttpContext=http},TempData=new TempDataDictionary(http,new EmptyTempData())};
    }
    [Fact]
    public async Task Payroll_batch_inputs_exclude_rejected_and_other_runs_claims_and_preserve_pcb_history()
    {
        await using var db = fixture.NewContext();
        var company = Company();
        db.Add(company);
        await db.SaveChangesAsync();
        var employee = new Employee { CompanyId = company.Id, FullName = "Batch test", IsActive = true };
        var start = new DateTime(2026, 10, 1);
        var end = start.AddMonths(1).AddDays(-1);
        var previousRun = new PayrollRun { CompanyId = company.Id, PayPeriod = "2026-09", Status = "Paid" };
        var currentRun = new PayrollRun { CompanyId = company.Id, PayPeriod = "2026-10", Status = "Calculated" };
        db.AddRange(employee, previousRun, currentRun);
        await db.SaveChangesAsync();

        EmployeeOvertimePay Overtime(decimal amount, string status, int? runId = null) => new()
        {
            EmployeeID = employee.Id, OvertimeDate = start, OvertimeType = "Normal",
            Amount = amount, Status = status, PayrollRunID = runId
        };
        EmployeeBonus Bonus(decimal amount, DateTime? approvedAt, int? runId = null, DateTime? rejectedAt = null) => new()
        {
            CompanyId = company.Id, EmployeeId = employee.Id, PayPeriod = "2026-10",
            Amount = amount, ApprovedAt = approvedAt, RejectedAt = rejectedAt, PayrollRunID = runId
        };
        db.AddRange(
            Overtime(10m, "Approved"),
            Overtime(20m, "Approved", currentRun.PayrollRunID),
            Overtime(300m, "Approved", previousRun.PayrollRunID),
            Overtime(400m, "Pending"),
            Bonus(11m, start),
            Bonus(22m, start, currentRun.PayrollRunID),
            Bonus(300m, start, previousRun.PayrollRunID),
            Bonus(400m, null),
            Bonus(500m, start, rejectedAt: start),
            new EmployeeAllowance { EmployeeID = employee.Id, EffectiveFrom = end, Amount = 12m },
            new EmployeeAllowance { EmployeeID = employee.Id, EffectiveFrom = end.AddDays(1), Amount = 99m },
            new EmployeeDeduction { EmployeeID = employee.Id, EffectiveFrom = start, Amount = 13m });
        var prior = new EmployeePcbHistory { EmployeeId = employee.Id, TaxYear = 2026, TaxMonth = 10, MtdPaid = 1m };
        db.Add(prior);
        await db.SaveChangesAsync();
        var service = new PayrollCalculationService(db, new WorkingCalendarService(db), new EpfScheduleService(db), new ContributionScheduleService(db));

        var fresh = await service.LoadRunInputsAsync([employee.Id], start, end, null, default);
        var refresh = await service.LoadRunInputsAsync([employee.Id], start, end, currentRun.PayrollRunID, default);
        Assert.Equal(10m, fresh.Overtime[employee.Id]);
        Assert.Equal(11m, fresh.Bonuses[employee.Id]);
        Assert.Equal(30m, refresh.Overtime[employee.Id]);
        Assert.Equal(33m, refresh.Bonuses[employee.Id]);
        Assert.Equal(12m, Assert.Single(refresh.Allowances[employee.Id]).Amount);
        Assert.Equal(13m, Assert.Single(refresh.Deductions[employee.Id]).Amount);

        await service.SavePcbHistoriesAsync(currentRun.PayrollRunID,
            [new EmployeePcbHistory { EmployeeId = employee.Id, TaxYear = 2026, TaxMonth = 10, MtdPaid = 42m }], default);
        await db.SaveChangesAsync();
        var history = await db.Set<EmployeePcbHistory>().AsNoTracking()
            .SingleAsync(row => row.EmployeeId == employee.Id && row.TaxYear == 2026 && row.TaxMonth == 10);
        Assert.Equal(prior.Id, history.Id);
        Assert.Equal(currentRun.PayrollRunID, history.PayrollRunId);
        Assert.Equal(42m, history.MtdPaid);
    }

    [Fact]
    public async Task Opening_payroll_does_not_recalculate_save_or_lock_any_payroll_items()
    {
        await using var db=fixture.NewContext();var c=Company();db.Add(c);await db.SaveChangesAsync();
        var run=new PayrollRun{CompanyId=c.Id,PayPeriod="2026-10",Status="Calculated",TotalGross=999,TotalNetPayout=888};db.Add(run);await db.SaveChangesAsync();
        var item=new PayrollItem{PayrollRunId=run.PayrollRunID,EmployeeId=99999,BasicSalary=999,GrossSalary=999,NetSalary=888};db.Add(item);await db.SaveChangesAsync();
        var model=RunPage(db,c.Id);await InitializePermissions(model);await model.OnGetAsync();
        Assert.True(model.CanManagePayroll);Assert.Equal(999,(await db.PayrollItems.AsNoTracking().SingleAsync(x=>x.Id==item.Id)).GrossSalary);
        Assert.Equal(888,(await db.PayrollRuns.AsNoTracking().SingleAsync(x=>x.PayrollRunID==run.PayrollRunID)).TotalNetPayout);
        Assert.DoesNotContain(db.ChangeTracker.Entries(),e=>e.State is EntityState.Modified or EntityState.Added or EntityState.Deleted);
    }
    [Theory]
    [InlineData("Calculated")]
    [InlineData("Validated")]
    public async Task Merged_approval_accepts_prepared_and_legacy_validated_runs_and_keeps_validation(string status)
    {
        await using var db=fixture.NewContext();var c=Company();db.Add(c);await db.SaveChangesAsync();
        var run=new PayrollRun{CompanyId=c.Id,PayPeriod="2026-10",Status=status};db.Add(run);await db.SaveChangesAsync();
        var item=new PayrollItem{PayrollRunId=run.PayrollRunID,EmployeeId=99999,BasicSalary=1000,GrossSalary=1000,NetSalary=-1};db.Add(item);await db.SaveChangesAsync();
        var model=RunPage(db,c.Id);await InitializePermissions(model);await model.OnPostApproveBatchAsync(run.PayrollRunID);
        Assert.Equal(status,(await db.PayrollRuns.AsNoTracking().SingleAsync(x=>x.PayrollRunID==run.PayrollRunID)).Status);
        item.NetSalary=1000;await db.SaveChangesAsync();await model.OnPostApproveBatchAsync(run.PayrollRunID);
        Assert.Equal("Approved",(await db.PayrollRuns.AsNoTracking().SingleAsync(x=>x.PayrollRunID==run.PayrollRunID)).Status);
    }
    [Fact]
    public async Task Bank_text_export_requires_saved_export_rights_even_for_an_HR_role()
    {
        await using var db=fixture.NewContext();var model=RunPage(db,1,new MergeNavigation(Grant("payroll-run") with{CanEdit=true}));await InitializePermissions(model);
        Assert.True(model.CanManagePayroll);Assert.False(model.CanExportBankFile);
        Assert.IsType<ForbidResult>(await model.OnGetDownloadBankFileAsync(1));
        var allowed=RunPage(db,1,new MergeNavigation(Grant("payroll-run") with{CanExport=true}));await InitializePermissions(allowed);
        Assert.True(allowed.CanExportBankFile);Assert.IsType<NotFoundResult>(await allowed.OnGetDownloadBankFileAsync(int.MaxValue));
    }
    [Fact]
    public void Age60_Epf_rates_use_company_configuration_and_keep_employee_overrides_and_exemptions()
    {
        var calculator=new EpfCalculator();var settings=new PayrollSetup{EpfEmployeeRate=.11m,EpfEmployeeRateAge60Plus=.01m,EpfEmployerRateAge60Plus=.05m,EpfEmployerRateBelowThreshold=.13m};
        var senior=calculator.Calculate(3000,true,Age60Above:true,settings);Assert.Equal(30,senior.Employee);Assert.Equal(150,senior.Employer);
        var junior=calculator.Calculate(3000,true,Age60Above:false,settings);Assert.Equal(330,junior.Employee);Assert.Equal(390,junior.Employer);
        var individual=calculator.Calculate(3000,true,Age60Above:true,settings,new EmployeeEpfSetting{EmployeeRateOverride=.02m,EmployerRateOverride=.06m});Assert.Equal(60,individual.Employee);Assert.Equal(180,individual.Employer);
        var exempt=calculator.Calculate(3000,true,Age60Above:true,settings,new EmployeeEpfSetting{IsExempt=true});Assert.Equal(0,exempt.Employee);Assert.Equal(0,exempt.Employer);
    }
    [Fact]
    public async Task Age60_schema_upgrade_is_approved_idempotent_and_preserves_existing_rates()
    {
        await using var db=fixture.NewContext();await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.PayrollSetup DROP COLUMN EpfEmployeeRateAge60Plus,EpfEmployerRateAge60Plus;");
        var root=ModuleAuditNavigationMigrationTests.Root();var sql=await File.ReadAllTextAsync(Path.Combine(root,"Database/Payroll/139_PayrollAge60EpfSettings.sql"));await db.Database.OpenConnectionAsync();
        Assert.Equal(56240,(await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApprovePayrollAge60EpfSettings',@value=1;");await db.Database.ExecuteSqlRawAsync(sql);
        var setting=new PayrollSetup{EpfEmployeeRateAge60Plus=.02m,EpfEmployerRateAge60Plus=.07m};db.Add(setting);await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root,"Database/Payroll/140_VerifyPayrollAge60EpfSettings.sql")));
        var saved=await db.PayrollSetup.AsNoTracking().SingleAsync(x=>x.Id==setting.Id);Assert.Equal(.02m,saved.EpfEmployeeRateAge60Plus);Assert.Equal(.07m,saved.EpfEmployerRateAge60Plus);
    }
    [Fact]
    public async Task Authorized_bank_file_contains_sanitized_company_scoped_synthetic_items()
    {
        await using var db=fixture.NewContext();var c=Company();db.Add(c);await db.SaveChangesAsync();
        var employee=new Employee{CompanyId=c.Id,EmployeeNo=Guid.NewGuid().ToString("N"),FullName="Synthetic|Bank\r\nEmployee",IsActive=true};db.Add(employee);await db.SaveChangesAsync();
        var run=new PayrollRun{CompanyId=c.Id,PayPeriod="2026-10",Status="Bank File Generated"};db.Add(run);await db.SaveChangesAsync();
        db.Add(new PayrollItem{PayrollRunId=run.PayrollRunID,EmployeeId=employee.Id,EmployeeNumber=employee.EmployeeNo,EmployeeName=employee.FullName,NetSalary=1000});await db.SaveChangesAsync();
        var page=RunPage(db,c.Id,new MergeNavigation(Grant("payroll-run") with{CanExport=true}));await InitializePermissions(page);
        var file=Assert.IsType<FileContentResult>(await page.OnGetDownloadBankFileAsync(run.PayrollRunID));
        Assert.Equal("text/plain",file.ContentType);
        var text=System.Text.Encoding.UTF8.GetString(file.FileContents);
        Assert.Contains("HEADER|HQHRMS|2026-10|",text);
        Assert.Contains($"PAYMENT|{employee.EmployeeNo}|Synthetic Bank Employee|1000.00",text);
        Assert.Contains("FOOTER|COUNT=1|TOTAL=1000.00",text);
    }
    [Fact]
    public async Task Overtime_GET_keeps_approval_chains_unchanged_and_explicit_routing_is_company_scoped()
    {
        await using var db=fixture.NewContext();var a=Company();var b=Company();db.AddRange(a,b);await db.SaveChangesAsync();
        var owner=new Employee{CompanyId=a.Id,EmployeeNo=Guid.NewGuid().ToString("N"),FullName="Synthetic OT employee",IsActive=true};var foreign=new Employee{CompanyId=b.Id,EmployeeNo=Guid.NewGuid().ToString("N"),FullName="Other company OT",IsActive=true};db.AddRange(owner,foreign);await db.SaveChangesAsync();
        var user=new UserAccount{EmployeeId=owner.Id,Email=Guid.NewGuid()+"@example.invalid",PasswordHash="fixture",IsActive=true};db.Add(user);await db.SaveChangesAsync();
        var own=new EmployeeOvertimePay{EmployeeID=(int)owner.Id,OvertimeDate=DateTime.Today,OvertimeType="Normal",Status="Pending",Hours=2,Amount=50};var other=new EmployeeOvertimePay{EmployeeID=(int)foreign.Id,OvertimeDate=DateTime.Today,OvertimeType="Normal",Status="Pending",Hours=2,Amount=50};db.AddRange(own,other);
        db.Add(new ApprovalFlow{CompanyId=a.Id,ProcessCode=ApprovalProcess.Overtime,Name="Synthetic OT flow",Levels=[new ApprovalFlowLevel{LevelOrder=1,LevelName="Review",ApproverType=ApprovalApproverType.Role,RoleCode="HR_MANAGER"}]});await db.SaveChangesAsync();
        var http=Context();((ClaimsIdentity)http.User.Identity!).AddClaims([new(ClaimTypes.NameIdentifier,user.Id.ToString()),new(CompanyClaims.CompanyId,a.Id.ToString()),new("employee_id",owner.Id.ToString())]);
        var approvals=new ApprovalFlowService(db,[new OvertimeApprovalOutcomeHandler(db)],new HrmsAuditWriter(db,new HttpContextAccessor{HttpContext=http}),TestApprovalNotifier(db));
        OvertimeClaimModel Page(bool approver)=>new(db,approvals,new MergeNavigation(Grant("overtime-approval") with{CanApprove=approver}),null!,null!) {PageContext=new PageContext{HttpContext=http},TempData=new TempDataDictionary(http,new EmptyTempData())};
        var page=Page(true);await InitializePermissions(page);await page.OnGetAsync();Assert.Contains(page.Claims,c=>c.EmployeeOvertimeID==own.EmployeeOvertimeID);Assert.DoesNotContain(page.Claims,c=>c.EmployeeOvertimeID==other.EmployeeOvertimeID);
        Assert.False(await db.ApprovalFlowRequests.AnyAsync(r=>r.ProcessCode==ApprovalProcess.Overtime&&r.EntityId==own.EmployeeOvertimeID));
        await page.OnPostApplyApprovalRulesAsync();Assert.True(await db.ApprovalFlowRequests.AnyAsync(r=>r.CompanyId==a.Id&&r.ProcessCode==ApprovalProcess.Overtime&&r.EntityId==own.EmployeeOvertimeID));
        Assert.False(await db.ApprovalFlowRequests.AnyAsync(r=>r.ProcessCode==ApprovalProcess.Overtime&&r.EntityId==other.EmployeeOvertimeID));
        Assert.IsType<NotFoundResult>(await page.OnPostApproveAsync(other.EmployeeOvertimeID));
        var denied=Page(false);await InitializePermissions(denied);Assert.IsType<ForbidResult>(await denied.OnPostApplyApprovalRulesAsync());
    }
}
