using System.Text.RegularExpressions;
using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class BranchIntegrationMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Workflow_lookup_indexes_install_repeatably()
    {
        await using var db = fixture.NewContext();
        Assert.StartsWith("HRMS_Tests_", db.Database.GetDbConnection().Database);
        foreach (var file in new[] { "089_Notifications.sql", "Payroll/091_PayrollDisputesClaimsShifts.sql" })
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database", file));
            await db.Database.ExecuteSqlRawAsync(sql);
            await db.Database.ExecuteSqlRawAsync(sql);
        }

        Assert.Equal(3, await db.Database.SqlQueryRaw<int>("""
            SELECT COUNT(*) AS [Value] FROM sys.indexes
            WHERE name IN ('IX_notification_recipients_OpenActions', 'IX_ClaimApplications_Employee_Status_Id',
                           'IX_PayrollErrorReports_Run_Employee_Status') AND is_disabled = 0
            """).SingleAsync());
    }

    [Fact]
    public async Task Payroll_carry_over_migration_is_repeatable_and_rejects_duplicate_claims()
    {
        await using var db = fixture.NewContext();
        Assert.StartsWith("HRMS_Tests_", db.Database.GetDbConnection().Database);
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "DROP INDEX IF EXISTS UX_PayrollCarryOverItems_ClaimId ON dbo.PayrollCarryOverItems;");
        var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),
            "Database", "226_PayrollClaimCarryOverUniqueness.sql"));
        await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT dbo.PayrollCarryOverItems (EmployeeId, ClaimId, Section, Description, Amount, Status, CreatedAt)
            VALUES (1, NULL, N'OTHER', N'Adjustment A', 10, N'Pending', SYSUTCDATETIME()),
                   (1, NULL, N'OTHER', N'Adjustment B', 10, N'Pending', SYSUTCDATETIME()),
                   (1, 123, N'OTHER', N'Test claim', 10, N'Pending', SYSUTCDATETIME());
            """);
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("""
            INSERT dbo.PayrollCarryOverItems (EmployeeId, ClaimId, Section, Description, Amount, Status, CreatedAt)
            VALUES (1, 123, N'OTHER', N'Duplicate test claim', 10, N'Pending', SYSUTCDATETIME());
            """));
        Assert.Equal(2601, error.Number);
    }

    [Fact]
    public void Retired_onboarding_is_not_mapped_or_compiled_and_approval_cannot_be_self_decided()
    {
        using var db=fixture.NewContext();
        Assert.DoesNotContain(db.Model.GetEntityTypes(),e=>e.GetTableName()?.StartsWith("onboarding_",StringComparison.OrdinalIgnoreCase)==true);
        var pages=new Microsoft.AspNetCore.Razor.Hosting.RazorCompiledItemLoader().LoadItems(typeof(HrmsLogin.Data.HrmsDbContext).Assembly);
        Assert.DoesNotContain(pages,p=>p.Identifier is "/Pages/Dashboard/Onboarding.cshtml" or "/Pages/Dashboard/RecruitmentOnboarding.cshtml" or "/Pages/Dashboard/OnboardingStagesSetup.cshtml");
        var request=new ApprovalFlowRequest{Status=ApprovalStatuses.Pending,ApplicantUserId=7,ApplicantEmployeeId=8};
        var step=new ApprovalFlowRequestStep{Status=ApprovalStatuses.Pending,AssignedUserId=7,RoleCode="SUPER_ADMIN"};
        Assert.False(HrmsLogin.Services.ApprovalFlowService.CanAct(new(7,8,new(["SUPER_ADMIN"])),request,step));
        Assert.False(HrmsLogin.Services.ApprovalFlowService.CanAct(new(9,8,new(["SUPER_ADMIN"])),request,step));
        Assert.False(HrmsLogin.Services.ApprovalFlowService.CanAct(new(9,10,new()),request,step));
        step.AssignedUserId=9;
        Assert.True(HrmsLogin.Services.ApprovalFlowService.CanAct(new(9,10,new()),request,step));
        step.Status=ApprovalStatuses.Waiting;
        Assert.False(HrmsLogin.Services.ApprovalFlowService.CanAct(new(9,10,new(["SUPER_ADMIN"])),request,step));
    }
    [Fact]
    public async Task Incoming_migrations_are_repeatable_and_preserve_staff_audits_and_retired_history()
    {
        await using var db=fixture.NewContext();
        Assert.StartsWith("HRMS_Tests_",db.Database.GetDbConnection().Database);
        var company=new Company{CompanyCode="MERGEFIX",CompanyName="Fictional integration",IsActive=true,CreatedAt=DateTimeOffset.UtcNow};db.Add(company);await db.SaveChangesAsync();
        var staff=new Employee{CompanyId=company.Id,FullName="Fictional retained staff",IsActive=true};db.Add(staff);await db.SaveChangesAsync();
        var audit=new AuditLog{EntityType="MergeFixture",EntityId=staff.Id,ActionDescription="Preserve fixture history",CreatedAt=DateTimeOffset.UtcNow};db.Add(audit);
        foreach(var code in new[]{"RECRUITMENT","RECRUITMENT_SETUP","LEAVE","PAYROLL","RECRUITMENT_ONBOARDING","ONBOARDING_STAGES_SETUP"})db.Add(new Module{ModuleCode=code,ModuleName=code,ModuleType="GROUP",IsActive=true});
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY,applied_at datetimeoffset DEFAULT SYSDATETIMEOFFSET());
            CREATE TABLE dbo.onboarding_cases(id bigint PRIMARY KEY, legacy_note nvarchar(100));
            INSERT dbo.onboarding_cases VALUES(42,N'Preserve retired history');
            CREATE TABLE dbo.EmployeeSalary(EmployeeSalaryID int IDENTITY PRIMARY KEY,EmployeeID bigint,BasicSalary decimal(18,2),EffectiveFrom datetime2,EffectiveTo datetime2 NULL,IsActive bit);
            ALTER TABLE dbo.approval_workflow_definitions DROP COLUMN department_id;
            DROP TABLE dbo.DepartmentShiftEmployees;
            DROP TABLE dbo.DepartmentShiftDepartments;
            DROP TABLE dbo.DepartmentShiftDays;
            DROP TABLE dbo.DepartmentShifts;
            DROP TABLE dbo.ApprovalFlowRequestSteps;
            DROP TABLE dbo.ApprovalFlowRequests;
            DROP TABLE dbo.ApprovalFlowLevels;
            DROP TABLE dbo.ApprovalFlows;
            DROP TABLE dbo.company_career_settings;
            """);
        var type=new ReferenceType{TypeCode="SALARY_TYPE",Name="Salary type",IsActive=true};db.Add(type);await db.SaveChangesAsync();
        db.Add(new ReferenceValue{ReferenceTypeId=type.Id,ValueCode="MONTHLY",ValueName="Monthly",IsActive=true});await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.EmployeeSalary(EmployeeID,BasicSalary,EffectiveFrom,IsActive) VALUES({staff.Id},1234,'2026-01-01',1)");
        var scripts=new[]{"Leave/103_DepartmentShiftsAndLeaveProration.sql","Leave/105_LeaveTypeUniquePerCompany .sql","109_MultilevalApproval.sql","Payroll/119_ApprovalFlowLeaveOvertimeBonus.sql","120_SplitApprovalSetuppages.sql","Payroll/121_RetireEmployeeSalaryTable.sql",
            "116_CompanyCareerSettingsAndVacancyPublicFields.sql","117_CareerPageSetupModule.sql","118_SplitMyInterviewsAndInterviewsModules.sql","119_RequisitionTwoStepUserGroupApproval.sql","120_InterviewOneStepUserGroupApproval.sql","121_OfferApprovalDepartmentRouting.sql","122_RetireOnboarding.sql"};
        foreach(var file in scripts)
        {
            var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database",file));
            for(var repeat=0;repeat<2;repeat++)foreach(var batch in Regex.Split(sql,@"^\s*GO\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase).Where(b=>!string.IsNullOrWhiteSpace(b)))
                await db.Database.ExecuteSqlRawAsync(batch);
        }
        foreach(var file in new[]{"Leave/104_VerifyDepartmentShiftsAndLeaveProration.sql","119_VerifyRequisitionTwoStepUserGroupApproval.sql","120_VerifyInterviewOneStepUserGroupApproval.sql","121_VerifyOfferApprovalDepartmentRouting.sql","122_VerifyRetireOnboarding.sql"})
            foreach(var batch in Regex.Split(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database",file)),@"^\s*GO\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase).Where(b=>!string.IsNullOrWhiteSpace(b)))
                await db.Database.ExecuteSqlRawAsync(batch);
        Assert.True(await db.Employees.AnyAsync(e=>e.Id==staff.Id&&e.FullName=="Fictional retained staff"));
        Assert.True(await db.AuditLogs.AnyAsync(a=>a.Id==audit.Id&&a.ActionDescription=="Preserve fixture history"));
        Assert.Equal(1234m,(await db.Set<EmployeeSalaryHistory>().SingleAsync(h=>h.EmployeeId==staff.Id)).BasicSalary);
        Assert.Equal(1,await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM dbo.onboarding_cases WHERE id=42 AND legacy_note=N'Preserve retired history'").SingleAsync());
        Assert.Equal(1,await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name=N'EmployeeSalary_retired'").SingleAsync());
    }
}
