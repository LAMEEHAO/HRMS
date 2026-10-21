using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Xunit;

namespace HRMS.Tests;

public sealed class OnboardingStagesAndTemplatesTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long _seed = 7200000;
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    private sealed class HostEnvironment : IWebHostEnvironment
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "hrms_tests_" + Guid.NewGuid().ToString("N"));
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get => _dir; set { } }
        public string WebRootPath { get => _dir; set { } }
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedHttpContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class OnboardingNavigation : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
            => Task.FromResult<ModuleAccess?>(new(1, "RECRUITMENT", "Recruitment", slug ?? "recruitment-management", "Recruitment",
                true, true, false, true, false, true, "COMPANY"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed record OnboardingScenario(
        long CompanyId,
        long HrUserId,
        long EmployeeId,
        long ApplicationId,
        long CaseId,
        long StagePreBoardingId,
        long StageDayOneId,
        long StageOrientationId,
        long StageCompletedId,
        Dictionary<string, long> Ref);

    private async Task<OnboardingScenario> SeedScenarioAsync(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref _seed, 100);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.DateTime);

        var company = new Company { Id = id, CompanyCode = $"ONB_C_{id}", CompanyName = $"Onboarding Test Company {id}", IsActive = true, Timezone = "Asia/Kuala_Lumpur", CreatedAt = now };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var refTypeCodes = new[] { "ONBOARDING_STATUS", "ONBOARDING_TASK_STATUS", "BANK", "RELATIONSHIP", "APPLICATION_STATUS", "OFFER_STATUS", "VACANCY_STATUS", "EMPLOYMENT_STATUS", "EMPLOYMENT_TYPE" };
        var refs = new Dictionary<string, long>();
        foreach (var code in refTypeCodes)
        {
            var rt = await db.ReferenceTypes.FirstOrDefaultAsync(r => r.TypeCode == code);
            if (rt == null)
            {
                rt = new ReferenceType { TypeCode = code, Name = code, IsActive = true, CreatedAt = now };
                db.ReferenceTypes.Add(rt);
                await db.SaveChangesAsync();
            }

            var values = code switch
            {
                "ONBOARDING_STATUS" => new[] { "PENDING", "IN_PROGRESS", "COMPLETED" },
                "ONBOARDING_TASK_STATUS" => new[] { "PENDING", "IN_PROGRESS", "COMPLETED" },
                "BANK" => new[] { "MAYBANK", "CIMB" },
                "RELATIONSHIP" => new[] { "SPOUSE", "PARENT" },
                "APPLICATION_STATUS" => new[] { "READY_FOR_INTERVIEW", "INTERVIEW", "OFFER", "REJECTED", "WITHDRAWN", "HIRED" },
                "OFFER_STATUS" => new[] { "DRAFT", "PENDING_APPROVAL", "APPROVED", "SENT", "ACCEPTED", "DECLINED", "EXPIRED" },
                "VACANCY_STATUS" => new[] { "OPEN", "CLOSED" },
                "EMPLOYMENT_STATUS" => new[] { "PROBATION", "CONFIRMED" },
                "EMPLOYMENT_TYPE" => new[] { "PERMANENT", "CONTRACT" },
                _ => []
            };

            foreach (var val in values)
            {
                var rv = await db.ReferenceValues.FirstOrDefaultAsync(r => r.ReferenceTypeId == rt.Id && r.ValueCode == val && r.CompanyId == null);
                if (rv == null)
                {
                    rv = new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = val, ValueName = val, IsActive = true, CreatedAt = now };
                    db.ReferenceValues.Add(rv);
                    await db.SaveChangesAsync();
                }
                refs[$"{code}:{val}"] = rv.Id;
            }
        }

        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_onb_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_onb_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_onb_numbers)');
            """);

        var hrUser = new UserAccount { Id = id + 1, Email = $"hr_{id}@test.com", IsActive = true, CreatedAt = now };
        db.Users.Add(hrUser);
        await db.SaveChangesAsync();

        var hrRole = await db.Roles.FirstOrDefaultAsync(r => r.RoleCode == "HR_MANAGER");
        if (hrRole == null)
        {
            hrRole = new Role { RoleCode = "HR_MANAGER", RoleName = "HR Manager", IsActive = true, CreatedAt = now };
            db.Roles.Add(hrRole);
            await db.SaveChangesAsync();
        }

        db.UserRoles.Add(new UserRole { UserId = hrUser.Id, RoleId = hrRole.Id, IsPrimary = true, ValidFrom = today.AddYears(-1) });

        // Seed 4 standard stages for this company
        var stagePre = new OnboardingStageDefinition { CompanyId = company.Id, StageCode = "PRE_BOARDING", StageName = "Pre-Boarding & Setup", Sequence = 1, IsFinalStage = false, IsActive = true, CreatedAt = now };
        var stageDay = new OnboardingStageDefinition { CompanyId = company.Id, StageCode = "DAY_ONE", StageName = "First Day Compliance", Sequence = 2, IsFinalStage = false, IsActive = true, CreatedAt = now };
        var stageOri = new OnboardingStageDefinition { CompanyId = company.Id, StageCode = "ORIENTATION", StageName = "Orientation", Sequence = 3, IsFinalStage = false, IsActive = true, CreatedAt = now };
        var stageComp = new OnboardingStageDefinition { CompanyId = company.Id, StageCode = "COMPLETED", StageName = "Completed", Sequence = 4, IsFinalStage = true, IsActive = true, CreatedAt = now };
        db.AddRange(stagePre, stageDay, stageOri, stageComp);
        await db.SaveChangesAsync();

        // Seed task templates
        db.AddRange(
            new OnboardingTaskTemplate { CompanyId = company.Id, StageDefinitionId = stagePre.Id, TaskCode = "MAILBOX", TaskName = "Create Mailbox", Category = "IT", OwnerRole = "IT", IsRequired = true, RelativeDueDays = -1, Sequence = 1, CreatedAt = now },
            new OnboardingTaskTemplate { CompanyId = company.Id, StageDefinitionId = stagePre.Id, TaskCode = "CONTRACT", TaskName = "Sign Contract", Category = "HR", OwnerRole = "HR", IsRequired = true, RelativeDueDays = 0, Sequence = 2, CreatedAt = now },
            new OnboardingTaskTemplate { CompanyId = company.Id, StageDefinitionId = stageDay.Id, TaskCode = "BANK", TaskName = "Bank Details", Category = "Finance", OwnerRole = "HR", IsRequired = true, RelativeDueDays = 0, Sequence = 1, CreatedAt = now },
            new OnboardingTaskTemplate { CompanyId = company.Id, StageDefinitionId = stageOri.Id, TaskCode = "ORIENTATION", TaskName = "Induction", Category = "HR", OwnerRole = "HR", IsRequired = true, RelativeDueDays = 7, Sequence = 1, CreatedAt = now }
        );

        var employee = new Employee { Id = id + 10, CompanyId = company.Id, EmployeeNo = $"EMP_{id}", FullName = $"Employee {id}", IsActive = true, DateOfJoining = new DateOnly(2026, 11, 1), CreatedAt = now };
        db.Employees.Add(employee);

        var app = new JobApplication { Id = id + 20, ApplicationNo = $"APP_{id}", StatusId = 1, CreatedAt = now };
        db.Add(app);
        await db.SaveChangesAsync();

        var obCase = new OnboardingCase
        {
            Id = id + 30,
            ApplicationId = app.Id,
            EmployeeId = employee.Id,
            OnboardingNo = $"ONB_{id}",
            StartDate = employee.DateOfJoining,
            StatusId = refs["ONBOARDING_STATUS:IN_PROGRESS"],
            AssignedHrUserId = hrUser.Id,
            CreatedAt = now
        };
        db.Add(obCase);
        await db.SaveChangesAsync();

        return new OnboardingScenario(
            company.Id,
            hrUser.Id,
            employee.Id,
            app.Id,
            obCase.Id,
            stagePre.Id,
            stageDay.Id,
            stageOri.Id,
            stageComp.Id,
            refs);
    }

    private RecruitmentService CreateService(HrmsDbContext db, OnboardingScenario s, long actorId)
    {
        var http = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, actorId.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.CompanyId.ToString())
                ], "test"))
            }
        };
        var companyCtx = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var clock = new CompanyTimeService(db, companyCtx);
        var nav = new OnboardingNavigation();
        var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx), clock);
        var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.invalid.test"
        }).Build());
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());
        var messaging = new RecruitmentMessaging(db, _protection, settings, null, null,EmailTemplateTestSetup.Renderer(db));
        return new RecruitmentService(db, lifecycle, audit, protector, null!, security, messaging, settings, clock);
    }

    [Fact]
    public async Task EnsureOnboardingTasks_PopulatesTasksFromTemplates_And_SetsCurrentStage()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        var employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);

        var input = new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "emergency",
            ContactName = "Jane Doe",
            ContactNumber = "0123456789",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"]
        };

        await svc.SaveOnboardingAsync(input, default);

        var tasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId && t.DeletedAt == null).ToListAsync();
        Assert.Equal(4, tasks.Count);

        // Verify tasks have stageDefinitionId, category, sequence, and relative due dates
        var mailboxTask = tasks.Single(t => t.TaskCode == "MAILBOX");
        Assert.Equal(s.StagePreBoardingId, mailboxTask.StageDefinitionId);
        Assert.Equal("IT", mailboxTask.Category);
        Assert.Equal(1, mailboxTask.Sequence);
        Assert.Equal(new DateTime(2026, 10, 31), mailboxTask.DueDate); // StartDate is 2026-11-01, relative -1 day

        var bankTask = tasks.Single(t => t.TaskCode == "BANK");
        Assert.Equal(s.StageDayOneId, bankTask.StageDefinitionId);
        Assert.Equal("Finance", bankTask.Category);

        var oriTask = tasks.Single(t => t.TaskCode == "ORIENTATION");
        Assert.Equal(s.StageOrientationId, oriTask.StageDefinitionId);
        Assert.Equal(new DateTime(2026, 11, 8), oriTask.DueDate); // +7 days

        // Case CurrentStageId initialized to first stage
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.Equal(s.StagePreBoardingId, obCase.CurrentStageId);
    }

    [Fact]
    public async Task RefreshOnboardingCaseStage_AdvancesToNextStage_WhenRequiredTasksComplete()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        var employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);

        // Initialize tasks by adding emergency contact
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "emergency",
            ContactName = "Jane Doe",
            ContactNumber = "0123456789",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"]
        }, default);

        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.Equal(s.StagePreBoardingId, obCase.CurrentStageId);

        // Complete Stage 1 tasks: MAILBOX and CONTRACT
        var stage1Tasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId && t.StageDefinitionId == s.StagePreBoardingId).ToListAsync();
        foreach (var task in stage1Tasks)
        {
            await svc.TaskAsync(new RecruitmentWorkflowInput
            {
                Id = task.Id,
                RowVersion = Convert.ToBase64String(task.RowVersion),
                Action = "complete"
            }, default);
        }

        // Verify case has now automatically advanced to Stage 2 (DAY_ONE)
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.Equal(s.StageDayOneId, obCase.CurrentStageId);
    }

    [Fact]
    public async Task CompletingOnboarding_MovesCaseToFinalStage()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        var employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);

        // 1. Add bank
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "bank",
            BankId = s.Ref["BANK:MAYBANK"],
            AccountHolder = "Employee",
            AccountNumber = "1234567890"
        }, default);

        // 2. Add emergency contact
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "emergency",
            ContactName = "Jane Doe",
            ContactNumber = "0123456789",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"]
        }, default);

        // Complete all required tasks
        var allTasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId).ToListAsync();
        foreach (var t in allTasks)
        {
            t.CompletedAt = DateTimeOffset.UtcNow;
            t.StatusId = s.Ref["ONBOARDING_TASK_STATUS:COMPLETED"];
        }
        await db.SaveChangesAsync();

        // 3. Complete onboarding
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "complete",
            DependantsReviewed = true
        }, default);

        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.NotNull(obCase.CompletedAt);
        Assert.Equal(s.Ref["ONBOARDING_STATUS:COMPLETED"], obCase.StatusId);
        Assert.Equal(s.StageCompletedId, obCase.CurrentStageId);
    }

    [Fact]
    public async Task ChangeOnboardingStage_GatingBlocksWhenRequiredTasksIncomplete()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        // Initialize tasks by running SaveOnboarding
        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        var employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "bank",
            BankId = s.Ref["BANK:MAYBANK"],
            AccountHolder = "Employee",
            AccountNumber = "1234567890"
        }, default);

        // Verify tasks were generated for Stage 1 (Pre-Boarding) and are incomplete
        var stage1Tasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId && t.StageDefinitionId == s.StagePreBoardingId && t.IsRequired).ToListAsync();
        Assert.NotEmpty(stage1Tasks);

        // Advancing to Stage 2 (Day One) should be blocked by Task Gating
        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ChangeOnboardingStageAsync(s.CaseId, s.StageDayOneId, default));
        Assert.Contains("required task", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Sign Contract", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ChangeOnboardingStage_AdvancesAndRollsBackSuccessfully()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        var employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "bank",
            BankId = s.Ref["BANK:MAYBANK"],
            AccountHolder = "Employee",
            AccountNumber = "1234567890"
        }, default);

        // Complete Stage 1 tasks
        var stage1Tasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId && t.StageDefinitionId == s.StagePreBoardingId).ToListAsync();
        foreach (var t in stage1Tasks)
        {
            t.CompletedAt = DateTimeOffset.UtcNow;
            t.StatusId = s.Ref["ONBOARDING_TASK_STATUS:COMPLETED"];
        }
        await db.SaveChangesAsync();

        // Advance to Stage 2 (Day One)
        await svc.ChangeOnboardingStageAsync(s.CaseId, s.StageDayOneId, default);

        var updatedCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.Equal(s.StageDayOneId, updatedCase.CurrentStageId);

        // Rollback back to Stage 1
        await svc.ChangeOnboardingStageAsync(s.CaseId, s.StagePreBoardingId, default);

        var rolledBackCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.Equal(s.StagePreBoardingId, rolledBackCase.CurrentStageId);
    }

    [Fact]
    public async Task SendWelcomeAboardPack_QueuesEmailAndAudits()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        // Add personal email to employee contact detail
        db.EmployeeContactDetails.Add(new EmployeeContactDetail
        {
            EmployeeId = s.EmployeeId,
            PersonalEmail = "newhire@test.com",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        // Send Welcome Aboard pack
        await svc.SendWelcomeAboardPackAsync(s.CaseId, default);

        // Verify outbox email queued
        var email = await db.Set<RecruitmentEmail>()
            .FirstOrDefaultAsync(e => e.ApplicationId == s.ApplicationId && e.TemplateCode == "WELCOME_ABOARD");
        Assert.NotNull(email);
        Assert.Equal("PENDING", email.Status);

        // Verify audit log recorded
        var audits = await db.AuditLogs.Where(a => a.EntityType == "Onboarding" && a.EntityId == s.CaseId).ToListAsync();
        Assert.Contains(audits, a => a.ActionDescription != null && a.ActionDescription.Contains("Welcome Aboard"));
    }

    [Fact]
    public async Task CompletingOnboarding_EnforcesComplianceGating()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);
        // Initialize case tasks
        await svc.EnsureOnboardingCaseReadyAsync(s.CaseId, default);
        db.ChangeTracker.Clear();

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        var employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);

        // 1. Attempting to complete with required tasks incomplete
        var ex1 = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "complete",
            DependantsReviewed = false
        }, default));
        Assert.Contains("Complete the required onboarding tasks", ex1.Message, StringComparison.OrdinalIgnoreCase);
        db.ChangeTracker.Clear();

        // Complete all tasks
        var tasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId).ToListAsync();
        Assert.NotEmpty(tasks);
        foreach (var t in tasks)
        {
            t.CompletedAt = DateTimeOffset.UtcNow;
            t.StatusId = s.Ref["ONBOARDING_TASK_STATUS:COMPLETED"];
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // 2. Dependants not reviewed
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        var exDep = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "complete",
            DependantsReviewed = false
        }, default));
        Assert.Contains("Review dependants", exDep.Message, StringComparison.OrdinalIgnoreCase);
        db.ChangeTracker.Clear();

        // 3. Bank missing
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        var ex2 = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "complete",
            DependantsReviewed = true
        }, default));
        Assert.Contains("bank", ex2.Message, StringComparison.OrdinalIgnoreCase);
        db.ChangeTracker.Clear();

        // Add bank
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "bank",
            BankId = s.Ref["BANK:MAYBANK"],
            AccountHolder = "Employee",
            AccountNumber = "1234567890"
        }, default);

        // 3. Emergency contact missing
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        var ex3 = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "complete",
            DependantsReviewed = true
        }, default));
        Assert.Contains("emergency", ex3.Message, StringComparison.OrdinalIgnoreCase);
        db.ChangeTracker.Clear();

        // Add emergency contact
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "emergency",
            ContactName = "Jane Doe",
            ContactNumber = "0123456789",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"]
        }, default);

        // 4. Complete onboarding successfully
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        employee = await db.Employees.SingleAsync(e => e.Id == s.EmployeeId);
        await svc.SaveOnboardingAsync(new OnboardingInput
        {
            Id = obCase.Id,
            RowVersion = Convert.ToBase64String(obCase.RowVersion),
            EmployeeVersion = Convert.ToBase64String(employee.RowVersion),
            Operation = "complete",
            DependantsReviewed = true
        }, default);

        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.NotNull(obCase.CompletedAt);
        Assert.True(obCase.DependantsReviewed);
        Assert.Equal(s.StageCompletedId, obCase.CurrentStageId);
    }

    [Fact]
    public async Task EnsureOnboardingCaseReadyAsync_GeneratesFallbackTasksAndInitializesStage()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        // Delete any existing task templates for this company to test fallback branch
        var templates = await db.Set<OnboardingTaskTemplate>().Where(t => t.CompanyId == s.CompanyId).ToListAsync();
        db.RemoveRange(templates);
        await db.SaveChangesAsync();

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        obCase.CurrentStageId = null;
        await db.SaveChangesAsync();

        // Run EnsureOnboardingCaseReadyAsync
        await svc.EnsureOnboardingCaseReadyAsync(s.CaseId, default);

        // Verify fallback tasks were generated
        var tasks = await db.Set<OnboardingTask>().Where(t => t.OnboardingCaseId == s.CaseId).ToListAsync();
        Assert.True(tasks.Count >= 7);
        Assert.All(tasks, t =>
        {
            Assert.NotNull(t.StageDefinitionId);
            Assert.False(string.IsNullOrWhiteSpace(t.Category));
            Assert.True(t.Sequence > 0);
        });

        // Verify case CurrentStageId was initialized
        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.NotNull(obCase.CurrentStageId);
        Assert.Equal(s.StagePreBoardingId, obCase.CurrentStageId);
    }

    [Fact]
    public void PreHireValidation_EnforcesMandatoryFieldsAndFormats()
    {
        var today = new DateOnly(2026, 10, 16);

        // 1. Invalid input: missing identity, future DOB, missing bank details, missing emergency contact
        var input = new RecruitmentInput
        {
            IdentityNumber = "",
            DateOfBirth = today.AddDays(10),
            BankId = null,
            BankAccountNumber = "",
            BankAccountHolderName = "",
            EmergencyContacts = [],
            DataConsent = true
        };
        var state = new ModelStateDictionary();
        RecruitmentPublicValidation.ValidatePreHireSubmission(input, null, state);

        Assert.False(state.IsValid);
        Assert.True(state.ContainsKey("Input.IdentityNumber"));
        Assert.True(state.ContainsKey("Input.DateOfBirth"));
        Assert.True(state.ContainsKey("Input.BankId"));
        Assert.True(state.ContainsKey("Input.BankAccountNumber"));
        Assert.True(state.ContainsKey("Input.BankAccountHolderName"));
        Assert.True(state.ContainsKey("Input.EmergencyContacts"));

        // 2. Valid input
        input.FullName = "John Doe";
        input.MobileNo = "0123456789";
        input.Address = "123 Jalan Ampang";
        input.IdentityNumber = "900101-14-1234";
        input.DateOfBirth = new DateOnly(1990, 1, 1);
        input.BankId = 1;
        input.BankAccountNumber = "1234567890";
        input.BankAccountHolderName = "John Doe";
        input.EmergencyContacts = [new() { ContactName = "Jane Doe", RelationshipId = 1, ContactNo = "0123456789" }];
        state.Clear();

        RecruitmentPublicValidation.ValidatePreHireSubmission(input, null, state);
        Assert.True(state.IsValid);
    }

    [Fact]
    public async Task TaskAsync_DependantsTask_SyncsCaseDependantsReviewed()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        var depTask = new OnboardingTask
        {
            OnboardingCaseId = s.CaseId,
            StageDefinitionId = s.StagePreBoardingId,
            TaskCode = "DEPENDANTS",
            TaskName = "Review dependants",
            Category = "HR",
            Sequence = 10,
            IsRequired = true,
            StatusId = s.Ref["ONBOARDING_TASK_STATUS:PENDING"],
            DueDate = DateTime.UtcNow.AddDays(1),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(depTask);
        await db.SaveChangesAsync();

        var obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.False(obCase.DependantsReviewed);

        // Complete the DEPENDANTS task
        await svc.TaskAsync(new RecruitmentWorkflowInput
        {
            Id = depTask.Id,
            RowVersion = Convert.ToBase64String(depTask.RowVersion),
            Action = "complete"
        }, default);

        obCase = await db.Set<OnboardingCase>().SingleAsync(c => c.Id == s.CaseId);
        Assert.True(obCase.DependantsReviewed);
    }

    [Fact]
    public async Task ConvertAsync_RejectsDuplicateCompanyLoginEmailUsedByAnotherUserInHrms()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s, s.HrUserId);

        var existingUserEmail = $"existing.user.{Guid.NewGuid():N}@company.test";
        db.Users.Add(new UserAccount
        {
            Email = existingUserEmail.ToLowerInvariant(),
            PasswordHash = "dummy",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyId,
            PositionId = 1,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Software Engineer",
            Openings = 5,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyId,
            ApplicationNo = $"APP_{Guid.NewGuid():N}",
            StatusId = s.Ref["APPLICATION_STATUS:OFFER"],
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(app);
        await db.SaveChangesAsync();

        var personal = new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Jane Candidate",
            PersonalEmail = "jane.personal@example.test",
            MobileNo = "0123456789",
            Address = "123 Test Street",
            EncryptedNricOrPassport = [1, 2, 3],
            NricOrPassportBlindIndex = [4, 5, 6],
            DateOfBirth = new DateOnly(1995, 1, 1),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(personal);
        db.Add(new ApplicantDeclaration
        {
            ApplicationId = app.Id,
            DataConsent = true,
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });
        var offer = new JobOffer
        {
            ApplicationId = app.Id,
            StatusId = s.Ref["OFFER_STATUS:ACCEPTED"],
            AcceptedAt = DateTimeOffset.UtcNow,
            ProposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
            BasicSalary = 5000m,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(offer);
        await db.SaveChangesAsync();

        var input = new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Convert.ToBase64String(offer.RowVersion),
            LoginEmail = existingUserEmail,
            UserGroupId = 1
        };

        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(input, default));
        Assert.Contains("already in use by another user in HRMS", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Blank email check
        input.LoginEmail = "";
        var exBlank = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(input, default));
        Assert.Contains("Enter a company email address", exBlank.Message, StringComparison.OrdinalIgnoreCase);
    }
}
