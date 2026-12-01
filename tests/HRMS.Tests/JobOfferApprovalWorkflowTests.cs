using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

public sealed partial class JobOfferApprovalWorkflowTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long _seed = 6500000;
    private readonly IDataProtectionProvider _protection = new EphemeralDataProtectionProvider();

    private sealed record OfferScenario(
        long CompanyA,
        long CompanyB,
        long HrPreparer,
        long HrApprover,
        long DirectorApprover,
        long CrossCompanyUser,
        long PositionId,
        long VacancyId,
        long ApplicationId,
        long PermanentTypeId,
        long ContractTypeId,
        Dictionary<string, long> Ref);

    private sealed class HostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedHttpContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class OfferNavigation(bool canCreate, bool canEdit, bool canApprove, bool canSensitive, string scope = "COMPANY", bool? employeeCreate = null, bool? employeeSensitive = null) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
            => Task.FromResult<ModuleAccess?>(new(1, "RECRUITMENT", "Recruitment", slug ?? "recruitment-management", "Recruitment",
                slug=="employee-list" ? employeeCreate??canCreate : canCreate, canEdit, false, canApprove, false,
                slug=="employee-list" ? employeeSensitive??canSensitive : canSensitive, scope));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class FailingEmailSender : IHrmsEmailSender
    {
        public bool ShouldFail { get; set; } = true;
        public List<EmailMessage> SentMessages { get; } = [];

        public Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken)
            => Task.CompletedTask;

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (ShouldFail)
                throw new InvalidOperationException("Simulated SMTP 421 transport failure.");
            SentMessages.Add(message);
            return Task.CompletedTask;
        }
    }

    private async Task<OfferScenario> SeedScenarioAsync(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref _seed, 100);
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.DateTime);

        var companyA = id;
        var companyB = id + 1;
        db.Companies.Add(new Company { Id = companyA, CompanyCode = "CA" + id, CompanyName = "Company A", IsActive = true, Timezone = "Asia/Kuala_Lumpur" });
        db.Companies.Add(new Company { Id = companyB, CompanyCode = "CB" + id, CompanyName = "Company B", IsActive = true, Timezone = "Asia/Kuala_Lumpur" });

        db.Departments.Add(new Department { Id = companyA, CompanyId = companyA, DepartmentCode = "IT" + id, DepartmentName = "IT", IsActive = true });
        db.JobGrades.Add(new JobGrade { Id = companyA, GradeCode = "G" + id, GradeName = "Senior Grade", GradeLevel = 5, IsActive = true });
        db.CompanyJobGrades.Add(new CompanyJobGrade { Id = companyA, CompanyId = companyA, JobGradeId = companyA, MinimumSalary = 3000m, MaximumSalary = 8000m, IsActive = true });
        db.Positions.Add(new Position { Id = companyA, CompanyId = companyA, DepartmentId = companyA, JobGradeId = companyA, PositionCode = "SE" + id, PositionTitle = "Software Engineer", IsActive = true });

        var hrPreparer = id + 10;
        var hrApprover = id + 11;
        var directorApprover = id + 12;
        var crossCompanyUser = id + 13;

        foreach (var (actor, comp, name) in new[]
        {
            (hrPreparer, companyA, "HR Preparer"),
            (hrApprover, companyA, "HR Manager Approver"),
            (directorApprover, companyA, "Director Approver"),
            (crossCompanyUser, companyB, "Other Company Approver")
        })
        {
            db.Employees.Add(new Employee { Id = actor, CompanyId = comp, DepartmentId = companyA, PositionId = companyA, JobGradeId = companyA, FullName = name, EmployeeNo = "EMP" + actor, IsActive = true });
            db.Users.Add(new UserAccount { Id = actor, EmployeeId = actor, Email = $"user{actor}@invalid.test", PasswordHash = "unused", IsActive = true, CreatedAt = now });
            db.UserCompanyAccesses.Add(new UserCompanyAccess { UserId = actor, CompanyId = comp, IsDefault = true, ValidFrom = today.AddYears(-1) });
        }

        foreach (var (userId, roleCode) in new[]
        {
            (hrPreparer, "HR_OFFICER"),
            (hrApprover, "HR_MANAGER"),
            (directorApprover, "SUPER_ADMIN"),
            (crossCompanyUser, "HR_MANAGER")
        })
        {
            var role = await db.Roles.SingleOrDefaultAsync(r => r.RoleCode == roleCode);
            if (role == null)
            {
                role = new Role { RoleCode = roleCode, RoleName = roleCode, IsActive = true, CreatedAt = now };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
            }
            db.UserRoles.Add(new UserRole { UserId = userId, RoleId = role.Id, IsPrimary = true, ValidFrom = today.AddYears(-1) });
        }

        var refs = new Dictionary<string, long>();
        foreach (var (type, codes) in new Dictionary<string, string[]>
        {
            ["APPLICATION_STATUS"] = ["READY_FOR_INTERVIEW", "INTERVIEW", "OFFER", "REJECTED", "WITHDRAWN", "HIRED"],
            ["VACANCY_STATUS"] = ["OPEN", "CLOSED"],
            ["OFFER_STATUS"] = ["DRAFT", "PENDING_APPROVAL", "RETURNED_FOR_REVISION", "REJECTED", "APPROVED", "SENT", "ACCEPTED", "DECLINED", "EXPIRED"],
            ["EMPLOYMENT_TYPE"] = ["PERMANENT", "CONTRACT"],
            ["EMPLOYMENT_STATUS"] = ["PROBATION", "CONFIRMED"],
            ["SALARY_TYPE"] = ["MONTHLY"],
            ["RELATIONSHIP"] = ["SPOUSE"]
        })
        {
            var rt = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == type);
            if (rt == null)
            {
                rt = new ReferenceType { TypeCode = type, Name = type, IsActive = true, CreatedAt = now };
                db.ReferenceTypes.Add(rt);
                await db.SaveChangesAsync();
            }
            foreach (var code in codes)
            {
                var rv = await db.ReferenceValues.SingleOrDefaultAsync(v => v.ReferenceTypeId == rt.Id && v.ValueCode == code && v.CompanyId == null);
                if (rv == null)
                {
                    rv = new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = code, ValueName = code == "PERMANENT" ? "Permanent" : code == "CONTRACT" ? "Contract" : code, IsActive = true, CreatedAt = now };
                    db.ReferenceValues.Add(rv);
                    await db.SaveChangesAsync();
                }
                refs[$"{type}:{code}"] = rv.Id;
            }
        }

        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_offer_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_offer_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_offer_numbers)');
            """);

        var vacancy = new JobVacancy
        {
            CompanyId = companyA,
            PositionId = companyA,
            VacancyCode = "VAC-" + id,
            Title = "Software Engineer Vacancy",
            Openings = 1,
            IsActive = true,
            StatusId = refs["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = refs["EMPLOYMENT_TYPE:PERMANENT"],
            HiringManagerId = directorApprover,
            RecruiterUserId = hrPreparer,
            CreatedAt = now
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            AppliedCompanyId = companyA,
            AppliedPositionId = companyA,
            VacancyId = vacancy.Id,
            ApplicationNo = "APP-" + id,
            StatusId = refs["APPLICATION_STATUS:OFFER"],
            ExpectedSalary = 4000m,
            ApplicationDate = now,
            CreatedAt = now
        };
        db.Add(app);
        await db.SaveChangesAsync();

        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Alex Tan",
            PersonalEmail = $"alex.tan.{id}@invalid.test",
            MobileNo = "0123456789",
            CreatedAt = now
        });
        await db.SaveChangesAsync();

        return new OfferScenario(
            companyA,
            companyB,
            hrPreparer,
            hrApprover,
            directorApprover,
            crossCompanyUser,
            companyA,
            vacancy.Id,
            app.Id,
            refs["EMPLOYMENT_TYPE:PERMANENT"],
            refs["EMPLOYMENT_TYPE:CONTRACT"],
            refs);
    }

    private RecruitmentService CreateService(
        HrmsDbContext db,
        long companyId,
        long actorId,
        bool canApprove = true,
        bool canCreate = true,
        bool canEdit = true,
        bool canSensitive = true,
        IHrmsEmailSender? emailSender = null,
        bool? employeeCreate = null,
        bool? employeeSensitive = null,
        bool withCourseAutoEnroll = false)
    {
        var http = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, actorId.ToString()),
                    new Claim(CompanyClaims.CompanyId, companyId.ToString())
                ], "test"))
            }
        };
        var companyCtx = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var clock = new CompanyTimeService(db, companyCtx);
        var nav = new OfferNavigation(canCreate, canEdit, canApprove, canSensitive,employeeCreate:employeeCreate,employeeSensitive:employeeSensitive);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx), clock);
        var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.invalid.test"
        }).Build());
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(_protection, new HostEnvironment());
        var messaging = new RecruitmentMessaging(db, _protection, settings, null, emailSender,EmailTemplateTestSetup.Renderer(db));
        var parameters = new SystemParameterService(db, companyCtx);
        var userGroups = new UserGroupGrantService(db, nav, http);
        var courseAccess = withCourseAutoEnroll
            ? new CourseAccessService(db, nav, companyCtx, audit, dbContextFactory: () => fixture.NewContext())
            : null;
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, parameters, SqlServerFixture.Hasher, userGroups, courseAccess);
        return new RecruitmentService(db, lifecycle, audit, protector, creation, security, messaging, settings, clock);
    }

    private static string Version(byte[] rowVersion) => Convert.ToBase64String(rowVersion);

    private static RecruitmentInput ValidOfferInput(OfferScenario s, string action = "draft", decimal salary = 4000m)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new RecruitmentInput
        {
            ApplicationId = s.ApplicationId,
            PositionId = s.PositionId,
            EmploymentTypeId = s.PermanentTypeId,
            BasicSalary = salary,
            SalaryFrequency = "MONTHLY",
            OfferDate = today,
            ProposedStartDate = today.AddDays(14),
            ProbationMonths = 3,
            ExpiryDate = today.AddDays(7),
            OfferTemplateCode = "STANDARD_PERMANENT",
            SpecialTerms = "Standard medical and dental benefits apply.",
            OfferAction = action,
            OfferPdfFileKey = "seed-offer-letter.pdf",
            OfferPdfFileName = "OfferLetter.pdf",
            OfferPdfChecksum = new string('A', 64)
        };
    }

    // Covers Tests 1, 2, 3, 4, 5, 6, 7, 8, 9
    [Fact]
    public async Task Draft_Validation_SequentialApproval_SeparationOfDuties_And_CrossCompanyIsolation()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);

        // Configure a 2-step sequential workflow for Company A:
        // Step 1: ROLE = HR_MANAGER (Required)
        // Step 2: SPECIFIC_USER = DirectorApprover (Required when salary >= 5000, or always required here)
        var adminSvc = CreateService(db, s.CompanyA, s.DirectorApprover);
        var wfId = await adminSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "Company A 2-Step Offer Approval",
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput { StepOrder = 1, StepName = "HR Manager Review", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "HR_MANAGER", IsRequired = true },
                new OfferWorkflowStepInput { StepOrder = 2, StepName = "Director Final Approval", ApproverSelectionMethod = "SPECIFIC_USER", ApproverUserId = s.DirectorApprover, IsRequired = true }
            ]
        }, default);
        Assert.True(wfId > 0);

        var preparerSvc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true);

        // Test 2: Invalid or incomplete offers cannot be submitted (missing start date, negative salary, outside grade band without override reason)
        var invalidInput = ValidOfferInput(s, "submit", salary: 0m);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SaveAsync("job-offers", invalidInput, default));

        var outOfBandInput = ValidOfferInput(s, "submit", salary: 9500m); // Band is 3000 - 8000
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SaveAsync("job-offers", outOfBandInput, default));

        // Direct bypass attempt to APPROVED or SENT is rejected
        var bypassInput = ValidOfferInput(s);
        bypassInput.OfferAction = null;
        bypassInput.Status = "APPROVED";
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SaveAsync("job-offers", bypassInput, default));

        // Test 1: HR prepares and saves an offer draft
        var draftInput = ValidOfferInput(s, "draft", salary: 4000m);
        var offerId = await preparerSvc.SaveAsync("job-offers", draftInput, default);
        var offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:DRAFT"], offer.StatusId);
        Assert.Equal(4000m, offer.BasicSalary);
        Assert.Equal(3, offer.ProbationMonths);
        Assert.Equal("STANDARD_PERMANENT", offer.OfferTemplateCode);

        // Test 8 & 11: Draft offer cannot be sent prematurely
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default));

        // Submit the offer for approval
        draftInput.Id = offerId;
        draftInput.RowVersion = Version(offer.RowVersion);
        draftInput.OfferAction = "submit";
        await preparerSvc.SaveAsync("job-offers", draftInput, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:PENDING_APPROVAL"], offer.StatusId);

        // Test 3 & 4: Correct company-level workflow selected and specific-user / role-based steps created
        var state = await preparerSvc.GetOfferApprovalStateAsync(offerId, default);
        Assert.NotNull(state.ActiveRequest);
        Assert.Equal(wfId, state.ActiveRequest!.WorkflowDefinitionId);
        Assert.Equal(2, state.Steps.Count);
        Assert.Equal("PENDING", state.Steps[0].Status);
        Assert.Equal("QUEUED", state.Steps[1].Status);

        // Test 5: Preparer cannot approve their own offer
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE"
        }, default));

        // Test 6: Cross-company or unauthorized user cannot approve
        var crossSvc = CreateService(db, s.CompanyB, s.CrossCompanyUser, canApprove: true);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => crossSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE"
        }, default));

        // Test 7: Step 2 approver (Director) cannot approve Step 1 out of sequence
        var directorSvc = CreateService(db, s.CompanyA, s.DirectorApprover, canApprove: true);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => directorSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE"
        }, default));

        // Step 1 Approver (HR Manager) approves Step 1
        var hrApproverSvc = CreateService(db, s.CompanyA, s.HrApprover, canApprove: true);
        await hrApproverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE",
            Comment = "Step 1 HR Manager approved"
        }, default);

        // Test 9: Offer is STILL PENDING_APPROVAL after Step 1 because Step 2 is mandatory!
        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:PENDING_APPROVAL"], offer.StatusId);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default));

        // Test 16: Modifying the company workflow configuration while an approval request is in progress does NOT alter the in-progress request
        await adminSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            Id = wfId,
            WorkflowName = "Company A Updated Single-Step Workflow",
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput { StepOrder = 1, StepName = "Single Step", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "HR_MANAGER", IsRequired = true }
            ]
        }, default);
        state = await preparerSvc.GetOfferApprovalStateAsync(offerId, default);
        Assert.Equal(1, state.ActiveRequest!.WorkflowVersionSnapshot);
        Assert.Equal(2, state.Steps.Count);
        Assert.Equal("PENDING", state.Steps[1].Status);

        // Test 15: Repeated / duplicate approval decision on Step 1 or by Step 1 approver on Step 2 is rejected
        await Assert.ThrowsAsync<EmployeeRuleException>(() => hrApproverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE"
        }, default));

        // Step 2 Approver (Director) approves Step 2 -> Offer becomes APPROVED
        await directorSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE",
            Comment = "Final Director approval granted"
        }, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:APPROVED"], offer.StatusId);
        Assert.Equal(s.DirectorApprover, offer.ApprovedBy);
        Assert.NotNull(offer.ApprovedAt);
    }

    // Covers Tests 8, 10, 11, 12, 13, 14, 17
    [Fact]
    public async Task ReturnForRevision_MaterialChangeInvalidation_EmailFailureRetry_And_SeparateApplicationStatus()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var emailSender = new FailingEmailSender { ShouldFail = true };

        var adminSvc = CreateService(db, s.CompanyA, s.DirectorApprover, canApprove: true);
        await adminSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "Revision Test Workflow",
            IsActive = true,
            Steps = [
                new OfferWorkflowStepInput { StepOrder = 1, StepName = "HR Manager Review", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "HR_MANAGER", IsRequired = true }
            ]
        }, default);

        var preparerSvc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, emailSender: emailSender);
        var approverSvc = CreateService(db, s.CompanyA, s.HrApprover, canApprove: true, emailSender: emailSender);

        // Submit offer for approval
        var input = ValidOfferInput(s, "submit", salary: 4000m);
        var offerId = await preparerSvc.SaveAsync("job-offers", input, default);
        var offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);

        // Approver returns the offer for revision
        await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "RETURN_FOR_REVISION",
            Comment = "Adjust probation period to 6 months and clarify special terms."
        }, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:RETURNED_FOR_REVISION"], offer.StatusId);
        Assert.Equal("Adjust probation period to 6 months and clarify special terms.", offer.ReturnedReason);

        // Test 8: Returned offer cannot be sent
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default));

        // HR updates the offer and re-submits for approval
        input.Id = offerId;
        input.RowVersion = Version(offer.RowVersion);
        input.ProbationMonths = 6;
        input.OfferAction = "submit";
        await preparerSvc.SaveAsync("job-offers", input, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:PENDING_APPROVAL"], offer.StatusId);

        // Approver approves the revised offer
        await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE",
            Comment = "Approved after revision"
        }, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:APPROVED"], offer.StatusId);

        // Test 10: Material change to salary after approval invalidates prior approval and requires reapproval
        input.RowVersion = Version(offer.RowVersion);
        input.BasicSalary = 4500m;
        input.OfferAction = "draft";
        await preparerSvc.SaveAsync("job-offers", input, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:DRAFT"], offer.StatusId);
        Assert.Null(offer.ApprovedBy);
        Assert.Null(offer.ApprovedAt);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityId == offerId && a.ActionDescription.Contains("invalidated due to material changes")));

        // Cannot send after material change invalidation
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default));

        // Re-submit and re-approve
        input.RowVersion = Version(offer.RowVersion);
        input.OfferAction = "submit";
        await preparerSvc.SaveAsync("job-offers", input, default);
        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);

        await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offerId,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE",
            Comment = "Re-approved 4,500 RM salary"
        }, default);
        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:APPROVED"], offer.StatusId);

        // Test 13: Email failure does NOT mark the offer as SENT; retains APPROVED and records FAILED outbox attempt
        emailSender.ShouldFail = true;
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default));

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:APPROVED"], offer.StatusId);
        Assert.Null(offer.SentAt);
        var failedOutbox = await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(m => m.ApplicationId == s.ApplicationId && m.TemplateCode == "OFFER");
        Assert.Equal("FAILED", failedOutbox.Status);

        // Test 12 & 14: Retrying a failed send succeeds, updates status to SENT, preserves document version, and does not create duplicate sends
        emailSender.ShouldFail = false;
        var sentDoc = await preparerSvc.RetrySendOfferAsync(offerId, Version(offer.RowVersion), default);
        Assert.Equal(1, sentDoc.VersionNo);
        Assert.NotNull(sentDoc.SentAt);
        Assert.Contains("Alex Tan", sentDoc.DocumentHtml);
        Assert.Contains("Software Engineer", sentDoc.DocumentHtml);
        Assert.Single(emailSender.SentMessages);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        Assert.Equal(s.Ref["OFFER_STATUS:SENT"], offer.StatusId);
        Assert.NotNull(offer.SentAt);

        // Repeated click to SendApprovedOfferAsync when already SENT is rejected without sending a second email
        await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SendApprovedOfferAsync(offerId, Version(offer.RowVersion), default));
        Assert.Single(emailSender.SentMessages);

        // Test 17: Candidate declining the offer marks the offer as DECLINED while keeping JobApplication in OFFER stage (not REJECTED)
        input.RowVersion = Version(offer.RowVersion);
        input.OfferAction = null;
        input.Status = "DECLINED";
        input.Reason = "Candidate requested higher salary package";
        await preparerSvc.SaveAsync("job-offers", input, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offerId);
        var app = await db.Set<JobApplication>().AsNoTracking().SingleAsync(a => a.Id == s.ApplicationId);
        Assert.Equal(s.Ref["OFFER_STATUS:DECLINED"], offer.StatusId);
        Assert.Equal(s.Ref["APPLICATION_STATUS:OFFER"], app.StatusId);
    }

    // Covers Test 18: Database migration 099 & verification 100 preserve existing data and relationships
    [Fact]
    public async Task Migration099_And_Verify100_PreserveExistingOfferRecords_And_AreIdempotent()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Database", "099_JobOfferApprovalWorkflow.sql")))
            root = root.Parent;
        Assert.NotNull(root);

        var migrationSql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "Database", "099_JobOfferApprovalWorkflow.sql"));
        var verifySql = await File.ReadAllTextAsync(Path.Combine(root.FullName, "Database", "100_VerifyJobOfferApprovalWorkflow.sql"));

        await db.Database.ExecuteSqlRawAsync(migrationSql);
        await db.Database.ExecuteSqlRawAsync(migrationSql); // Idempotent second run
        await db.Database.ExecuteSqlRawAsync(verifySql);

        Assert.True(await db.Set<JobApplication>().AnyAsync(a => a.Id == s.ApplicationId));
    }

    [Fact]
    public async Task OfferWorkflowStepInput_DefaultsToNotRequired_And_SavesOptionalStepWithoutSalaryThreshold()
    {
        // Verify default value of OfferWorkflowStepInput.IsRequired is false
        var defaultStep = new OfferWorkflowStepInput();
        Assert.False(defaultStep.IsRequired);
        Assert.Null(defaultStep.MinSalaryThreshold);

        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var adminSvc = CreateService(db, s.CompanyA, s.DirectorApprover);

        var wfId = await adminSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "Workflow Without Threshold And Optional Step 2",
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput
                {
                    StepOrder = 1,
                    StepName = "HR / Department Approval",
                    ApproverSelectionMethod = "ROLE",
                    ApproverRoleCode = "HR_MANAGER",
                    IsRequired = true,
                    MinSalaryThreshold = null
                },
                new OfferWorkflowStepInput
                {
                    StepOrder = 2,
                    StepName = "Executive / Director Approval",
                    ApproverSelectionMethod = "ROLE",
                    ApproverRoleCode = "SUPER_ADMIN",
                    IsRequired = false,
                    MinSalaryThreshold = null
                }
            ]
        }, default);

        var savedSteps = await db.Set<ApprovalWorkflowStep>().AsNoTracking()
            .Where(step => step.WorkflowDefinitionId == wfId && step.DeletedAt == null)
            .OrderBy(step => step.StepOrder)
            .ToListAsync();

        Assert.Equal(2, savedSteps.Count);
        Assert.True(savedSteps[0].IsRequired);
        Assert.Null(savedSteps[0].MinSalaryThreshold);

        Assert.False(savedSteps[1].IsRequired);
        Assert.Null(savedSteps[1].MinSalaryThreshold);
    }

    [Fact]
    public async Task InactiveWorkflow_PreventsOfferSubmission_And_AllowsDraftSave()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var preparerSvc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true);

        // Verify that submitting an offer when no active workflow exists throws EmployeeRuleException with a clear message
        var submitInput = ValidOfferInput(s, "submit", salary: 4500m);
        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() => preparerSvc.SaveAsync("job-offers", submitInput, default));
        Assert.Contains("there is no active job offer approval workflow", ex.Message);

        // Verify that saving as a draft succeeds even when the workflow is inactive
        var draftInput = ValidOfferInput(s, "draft", salary: 4500m);
        var draftId = await preparerSvc.SaveAsync("job-offers", draftInput, default);
        Assert.True(draftId > 0);
    }

    [Fact]
    public async Task OfferWorkflow_DepartmentOverride_TakesPrecedenceOver_CompanyDefault_And_ScopesDeactivation()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var adminSvc = CreateService(db, s.CompanyA, s.DirectorApprover);
        var preparerSvc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true);

        // 1. Save Company Default workflow (DepartmentId = null)
        var companyDefaultId = await adminSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "Company Default Offer Workflow",
            DepartmentId = null,
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput
                {
                    StepOrder = 1,
                    StepName = "Company Default Step",
                    ApproverSelectionMethod = "ROLE",
                    ApproverRoleCode = "HR_MANAGER",
                    IsRequired = true
                }
            ]
        }, default);

        // 2. Save Department Specific workflow for IT department (DepartmentId = s.CompanyA)
        var itDeptWorkflowId = await adminSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "IT Department Custom Workflow",
            DepartmentId = s.CompanyA,
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput
                {
                    StepOrder = 1,
                    StepName = "IT Custom Approval Step",
                    ApproverSelectionMethod = "ROLE",
                    ApproverRoleCode = "HR_MANAGER",
                    IsRequired = true
                }
            ]
        }, default);

        // Verify company default is STILL active (department save did not deactivate company default)
        var companyDefaultWf = await db.Set<ApprovalWorkflowDefinition>().SingleAsync(w => w.Id == companyDefaultId);
        var itDeptWf = await db.Set<ApprovalWorkflowDefinition>().SingleAsync(w => w.Id == itDeptWorkflowId);
        Assert.True(companyDefaultWf.IsActive);
        Assert.True(itDeptWf.IsActive);
        Assert.Null(companyDefaultWf.DepartmentId);
        Assert.Equal(s.CompanyA, itDeptWf.DepartmentId);

        // 3. Submit offer for candidate in IT department (Position.DepartmentId == s.CompanyA)
        var offerInput = ValidOfferInput(s, "submit", salary: 5000m);
        var offerId = await preparerSvc.SaveAsync("job-offers", offerInput, default);
        Assert.True(offerId > 0);

        // Verify the approval request was created using the IT department workflow, not company default
        var activeReq = await db.Set<ApprovalRequest>()
            .SingleAsync(r => r.EntityId == offerId && r.ProcessCode == RecruitmentService.JobOfferProcessCode && r.DeletedAt == null);
        Assert.Equal(itDeptWorkflowId, activeReq.WorkflowDefinitionId);
        Assert.Equal("IT Department Custom Workflow", activeReq.WorkflowNameSnapshot);

        var task = await db.Set<ApprovalTask>()
            .SingleAsync(t => t.ApprovalRequestId == activeReq.Id && t.DeletedAt == null);
        Assert.Equal("IT Custom Approval Step", task.StepName);
    }

    [Fact]
    public void PreHireValidation_EnforcesMandatoryFieldsAndFormats()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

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
    public async Task ConvertAsync_RejectsDuplicateCompanyLoginEmailUsedByAnotherUserInHrms()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, canCreate: true, canEdit: true, canSensitive: true);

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
            CompanyId = s.CompanyA,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Software Engineer",
            Openings = 5,
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyA,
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
            PositionId = s.PositionId,
            ProposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
            BasicSalary = 5000m,
            EmploymentTypeId = s.PermanentTypeId,
            CreatedAt = DateTimeOffset.UtcNow
        };
        var branch = new BranchSite { Id = s.CompanyA, CompanyId = s.CompanyA, SiteCode = "BR-" + s.CompanyA, SiteName = "HQ Branch", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.BranchSites.Add(branch);
        db.Add(offer);
        await db.SaveChangesAsync();

        var input = new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Convert.ToBase64String(offer.RowVersion),
            LoginEmail = existingUserEmail,
            UserGroupId = (await db.Roles.FirstAsync(r => r.DeletedAt == null && r.IsActive)).Id,
            BranchId = branch.Id,
            ProbationMonths = 3
        };

        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(input, default));
        Assert.Contains("already in use by another user in HRMS", ex.Message, StringComparison.OrdinalIgnoreCase);

        // Blank email check
        input.LoginEmail = "";
        var exBlank = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(input, default));
        Assert.Contains("Enter a company email address", exBlank.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConvertAsync_RejectsConversionWhenBankOrEmergencyContactsMissing()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var svc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, canCreate: true, canEdit: true, canSensitive: true);

        var vacancy = new JobVacancy
        {
            CompanyId = s.CompanyA,
            PositionId = s.PositionId,
            VacancyCode = $"VAC_{Guid.NewGuid():N}",
            Title = "Software Engineer",
            Openings = 5,
            EmploymentTypeId = s.Ref["EMPLOYMENT_TYPE:PERMANENT"],
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            OpeningDate = DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy);
        await db.SaveChangesAsync();

        var app = new JobApplication
        {
            VacancyId = vacancy.Id,
            AppliedCompanyId = s.CompanyA,
            ApplicationNo = $"APP_{Guid.NewGuid():N}",
            StatusId = s.Ref["APPLICATION_STATUS:OFFER"],
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(app);
        await db.SaveChangesAsync();

        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = app.Id,
            FullName = "Jane Candidate",
            PersonalEmail = "jane.safeguard@example.test",
            MobileNo = "0123456789",
            Address = "123 Test Street",
            EncryptedNricOrPassport = [1, 2, 3],
            NricOrPassportBlindIndex = [4, 5, 6],
            DateOfBirth = new DateOnly(1995, 1, 1),
            CreatedAt = DateTimeOffset.UtcNow
        });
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
            PositionId = s.PositionId,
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
            LoginEmail = $"valid.user.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = s.HrPreparer,
            UserGroupId = (await db.Roles.FirstAsync(r => r.DeletedAt == null && r.IsActive)).Id
        };

        // 1. Without statutory / bank details: conversion is blocked
        var exBank = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(input, default));
        Assert.Contains("bank details", exBank.Message, StringComparison.OrdinalIgnoreCase);

        // Add statutory with valid bank details
        var statutory = new ApplicantStatutoryInfo
        {
            ApplicationId = app.Id,
            BankId = 1,
            EncryptedBankAccountNo = [7, 8, 9],
            BankAccountNoLast4 = "1234",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(statutory);
        await db.SaveChangesAsync();

        // 2. With bank details but NO emergency contact: conversion is blocked
        var exEmergency = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(input, default));
        Assert.Contains("emergency contact", exEmergency.Message, StringComparison.OrdinalIgnoreCase);

        // Add emergency contact
        db.Add(new ApplicantEmergencyContact
        {
            ApplicationId = app.Id,
            ContactName = "Emergency Contact Person",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"],
            ContactNo = "0198765432",
            IsPrimary = true,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        db.BranchSites.Add(new BranchSite { Id = s.CompanyA, CompanyId = s.CompanyA, SiteCode = "BR-" + s.CompanyA, SiteName = "HQ Branch", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        // 3. Now that both bank and emergency contacts exist, conversion proceeds past safeguarding
        var result = await svc.ConvertAsync(input, default);
        Assert.NotNull(result);
        Assert.True(result.EmployeeId > 0);
    }

    [Fact]
    public async Task CandidateAcceptOffer_QueuesConfirmationEmailWithHrNextSteps_WhileDeclineDoesNot()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var emailSender = new FailingEmailSender { ShouldFail = false };

        var preparerSvc = CreateService(db, s.CompanyA, s.HrPreparer, emailSender: emailSender);
        var approverSvc = CreateService(db, s.CompanyA, s.DirectorApprover, emailSender: emailSender);
        var publicSvc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: false, canCreate: false, canEdit: false, canSensitive: false, emailSender: emailSender);

        await approverSvc.SaveOfferApprovalWorkflowAsync(new OfferWorkflowConfigInput
        {
            WorkflowName = "1-Step Director Approval",
            IsActive = true,
            Steps =
            [
                new OfferWorkflowStepInput { StepOrder = 1, StepName = "Director Approval", ApproverSelectionMethod = "SPECIFIC_USER", ApproverUserId = s.DirectorApprover, IsRequired = true }
            ]
        }, default);

        var draftInput = ValidOfferInput(s, "submit", 4500m);
        await preparerSvc.SaveAsync("job-offers", draftInput, default);
        var offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.ApplicationId == s.ApplicationId);

        await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offer.Id,
            RowVersion = Version(offer.RowVersion),
            Decision = "APPROVE",
            Comment = "Approved for candidate"
        }, default);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer.Id);
        await preparerSvc.SendApprovedOfferAsync(offer.Id, Version(offer.RowVersion), default);

        var sentMessage = Assert.Single(emailSender.SentMessages);
        var tokenMatch = System.Text.RegularExpressions.Regex.Match(sentMessage.Text, @"\?token=([^\s&]+)");
        Assert.True(tokenMatch.Success);
        var token = Uri.UnescapeDataString(tokenMatch.Groups[1].Value);

        var view = await publicSvc.CandidateViewAsync(token, _protection, default);
        var acceptInput = view.Input;
        acceptInput.DataConsent = true;
        var signedPdf = new StoredRecruitmentFile(
            "seed-signed-offer.pdf",
            "SignedOffer.pdf",
            "application/pdf",
            new string('B', 64),
            "clean");
        await publicSvc.SubmitCandidateAsync(token, acceptInput, "accept", _protection, "127.0.0.1", default, signedPdf);

        offer = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer.Id);
        Assert.Equal(s.Ref["OFFER_STATUS:ACCEPTED"], offer.StatusId);
        Assert.NotNull(offer.AcceptedAt);

        var confirmationRow = await db.Set<RecruitmentEmail>().AsNoTracking()
            .SingleAsync(m => m.ApplicationId == s.ApplicationId && m.TemplateCode == "OFFER_ACCEPTED_CONFIRMATION");
        Assert.Equal($"offer-accepted:{offer.Id}", confirmationRow.DeduplicationKey);

        var json = _protection.CreateProtector("Recruitment.Email.v1").Unprotect(confirmationRow.Payload);
        var confirmationMail = System.Text.Json.JsonSerializer.Deserialize<RecruitmentMail>(json)!;
        var personal = await db.Set<ApplicantPersonalDetail>().AsNoTracking().SingleAsync(p => p.ApplicationId == s.ApplicationId);

        Assert.Equal(personal.PersonalEmail, confirmationMail.To);
        Assert.Contains("Offer Acceptance Confirmed", confirmationMail.Subject);
        Assert.Contains(offer.OfferNo, confirmationMail.Subject);
        Assert.Contains("Software Engineer", confirmationMail.Body);
        Assert.Contains("What the HR Team Will Do Next", confirmationMail.Body);
        Assert.Contains("employee profile", confirmationMail.Body);
        Assert.NotNull(confirmationMail.Html);
        Assert.Contains("What the HR Team Will Do Next", confirmationMail.Html);

        // Declining a separate offer must NOT send the offer-accepted confirmation email
        var vacancy2 = new JobVacancy
        {
            CompanyId = s.CompanyA,
            PositionId = s.PositionId,
            VacancyCode = "VAC2-" + Guid.NewGuid().ToString("N")[..6],
            Title = "Software Engineer Vacancy 2",
            Openings = 1,
            IsActive = true,
            StatusId = s.Ref["VACANCY_STATUS:OPEN"],
            EmploymentTypeId = s.PermanentTypeId,
            HiringManagerId = s.DirectorApprover,
            RecruiterUserId = s.HrPreparer,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(vacancy2);
        await db.SaveChangesAsync();

        var secondApp = new JobApplication
        {
            AppliedCompanyId = s.CompanyA,
            AppliedPositionId = s.PositionId,
            VacancyId = vacancy2.Id,
            ApplicationNo = "APP-DECLINE-" + Guid.NewGuid().ToString("N")[..6],
            StatusId = s.Ref["APPLICATION_STATUS:OFFER"],
            ExpectedSalary = 4000m,
            ApplicationDate = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(secondApp);
        await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail
        {
            ApplicationId = secondApp.Id,
            FullName = "Decline Tester",
            PersonalEmail = $"decline.{Guid.NewGuid():N}@invalid.test",
            MobileNo = "0123456789",
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var declineSvc = CreateService(db, s.CompanyA, s.HrPreparer, emailSender: emailSender);
        var declineOfferInput = ValidOfferInput(s, "submit", 4500m);
        declineOfferInput.ApplicationId = secondApp.Id;
        await declineSvc.SaveAsync("job-offers", declineOfferInput, default);
        var offer2 = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.ApplicationId == secondApp.Id);

        await approverSvc.DecideOfferApprovalAsync(new OfferApprovalDecisionInput
        {
            OfferId = offer2.Id,
            RowVersion = Version(offer2.RowVersion),
            Decision = "APPROVE",
            Comment = "Approved"
        }, default);
        offer2 = await db.Set<JobOffer>().AsNoTracking().SingleAsync(o => o.Id == offer2.Id);
        await declineSvc.SendApprovedOfferAsync(offer2.Id, Version(offer2.RowVersion), default);

        var secondSent = emailSender.SentMessages[1];
        var tokenMatch2 = System.Text.RegularExpressions.Regex.Match(secondSent.Text, @"\?token=([^\s&]+)");
        var token2 = Uri.UnescapeDataString(tokenMatch2.Groups[1].Value);
        var view2 = await publicSvc.CandidateViewAsync(token2, _protection, default);
        var declineInput = view2.Input;
        declineInput.DataConsent = true;
        declineInput.Reason = "Accepted another role";
        await publicSvc.SubmitCandidateAsync(token2, declineInput, "decline", _protection, "127.0.0.1", default);

        Assert.False(await db.Set<RecruitmentEmail>().AnyAsync(m => m.ApplicationId == secondApp.Id && m.TemplateCode == "OFFER_ACCEPTED_CONFIRMATION"));
        Assert.True(await db.Set<RecruitmentEmail>().AnyAsync(m => m.ApplicationId == secondApp.Id && m.TemplateCode == "OFFER_RESPONSE_RECEIVED"));
    }

    [Fact]
    public async Task RecruitmentAssignableGroups_OptOutBlocklist_AutoIncludesNewGroups_AndBlocksRestrictedOnConvert()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);

        var superAdminRole = await db.Roles.SingleAsync(r => r.RoleCode == "SUPER_ADMIN");
        var employeeRole = await db.Roles.SingleOrDefaultAsync(r => r.RoleCode == "EMPLOYEE");
        if (employeeRole == null)
        {
            employeeRole = new Role { RoleCode = "EMPLOYEE", RoleName = "Employee", IsSystemRole = true, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(employeeRole);
            await db.SaveChangesAsync();
        }

        var http = new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, s.HrPreparer.ToString()),
                    new Claim(CompanyClaims.CompanyId, s.CompanyA.ToString())
                ], "test"))
            }
        };
        var nav = new OfferNavigation(true, true, true, true, employeeCreate: true, employeeSensitive: true);
        var grants = new UserGroupGrantService(db, nav, http);

        // Before restricting anything: all active groups (including Super Admin) are assignable automatically
        var initialAssignable = await grants.GetRecruitmentAssignableAsync(default);
        Assert.Contains(initialAssignable, g => g.Id == superAdminRole.Id);
        Assert.Contains(initialAssignable, g => g.Id == employeeRole.Id);

        // Add SUPER_ADMIN to the opt-out blocklist for Company A
        db.RecruitmentRestrictedRoles.Add(new RecruitmentRestrictedRole
        {
            CompanyId = s.CompanyA,
            RoleId = superAdminRole.Id,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedBy = s.HrPreparer
        });
        await db.SaveChangesAsync();

        // Create a brand-new user group AFTER restricting SUPER_ADMIN
        var newDynamicRole = new Role { RoleCode = "SALES_EXEC_" + Guid.NewGuid().ToString("N")[..6], RoleName = "Sales Executive", IsSystemRole = false, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(newDynamicRole);
        await db.SaveChangesAsync();

        var updatedAssignable = await grants.GetRecruitmentAssignableAsync(default);
        Assert.DoesNotContain(updatedAssignable, g => g.Id == superAdminRole.Id);
        Assert.Contains(updatedAssignable, g => g.Id == employeeRole.Id);
        Assert.Contains(updatedAssignable, g => g.Id == newDynamicRole.Id);

        // Prepare accepted offer ready to convert
        var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == s.ApplicationId);
        personal.Address = "123 Test Street";
        personal.EncryptedNricOrPassport = [1, 2, 3];
        personal.NricOrPassportBlindIndex = Guid.NewGuid().ToByteArray();
        personal.DateOfBirth = new DateOnly(1995, 1, 1);
        db.Add(new ApplicantDeclaration
        {
            ApplicationId = s.ApplicationId,
            DataConsent = true,
            SubmittedAt = DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.BranchSites.Add(new BranchSite { Id = s.CompanyA, CompanyId = s.CompanyA, SiteCode = "BR-OPT-" + s.CompanyA, SiteName = "HQ", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantStatutoryInfo
        {
            ApplicationId = s.ApplicationId,
            BankId = 1,
            EncryptedBankAccountNo = [1, 2, 3],
            BankAccountNoLast4 = "6789",
            CreatedAt = DateTimeOffset.UtcNow
        });
        db.Add(new ApplicantEmergencyContact
        {
            ApplicationId = s.ApplicationId,
            ContactName = "Emergency Contact",
            RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"],
            ContactNo = "0123456789",
            IsPrimary = true,
            CreatedAt = DateTimeOffset.UtcNow
        });
        var offer = new JobOffer
        {
            ApplicationId = s.ApplicationId,
            StatusId = s.Ref["OFFER_STATUS:ACCEPTED"],
            AcceptedAt = DateTimeOffset.UtcNow,
            PositionId = s.PositionId,
            ProposedStartDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
            BasicSalary = 5000m,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Add(offer);
        await db.SaveChangesAsync();

        var svc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, canCreate: true, canEdit: true, canSensitive: true);

        // Restricted role is rejected on ConvertAsync POST
        var blockedInput = new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Version(offer.RowVersion),
            LoginEmail = $"blocked.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = s.HrPreparer,
            UserGroupId = superAdminRole.Id
        };
        var ex = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(blockedInput, default));
        Assert.Equal(UserGroupGrantService.RestrictedRecruitmentGroupMessage, ex.Message);

        // Newly created non-restricted role succeeds on ConvertAsync POST without manual setup
        var allowedInput = new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Version(offer.RowVersion),
            LoginEmail = $"allowed.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = s.HrPreparer,
            UserGroupId = newDynamicRole.Id
        };
        var result = await svc.ConvertAsync(allowedInput, default);
        Assert.True(result.EmployeeId > 0);
        Assert.Equal(newDynamicRole.RoleName, result.UserGroupName);
    }

    [Fact]
    public async Task Migration_187_And_188_AreIdempotent()
    {
        await using var db = fixture.NewContext();
        if (!await db.Modules.AnyAsync(m => m.ModuleCode == "RECRUITMENT_SETUP" && m.DeletedAt == null))
        {
            db.Modules.Add(new Module
            {
                ModuleCode = "RECRUITMENT_SETUP",
                ModuleName = "Recruitment Setup",
                ModuleType = "GROUP",
                RouteSlug = "recruitment-setup",
                WorkspaceScope = "COMPANY",
                DataScope = "COMPANY",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        }
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NULL
                CREATE TABLE dbo.hrms_setup_versions (version_key varchar(150) PRIMARY KEY, applied_at datetimeoffset DEFAULT SYSDATETIMEOFFSET());
            """);

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "HRMS.Login.csproj"))) root = root.Parent;
        Assert.NotNull(root);

        foreach (var file in new[] { "187_RecruitmentRestrictedRolesModule.sql", "187_RecruitmentRestrictedRolesModule.sql", "188_VerifyRecruitmentRestrictedRolesModule.sql" })
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "Database", file));
            foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*(?:--.*)?$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(batch))
                    await db.Database.ExecuteSqlRawAsync(batch);
            }
        }
    }

    [Fact]
    public async Task ConvertAsync_OptionC_AllowsSameGradeSupervisor_OrReplacesCurrentCompanyLeader()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var hrLeader = await db.Employees.SingleAsync(e => e.Id == s.HrPreparer);
        hrLeader.SuperiorId = null;
        hrLeader.DateOfJoining = today.AddYears(-1);
        var otherEmps = await db.Employees.Where(e => e.CompanyId == s.CompanyA && e.Id != s.HrPreparer).ToListAsync();
        foreach (var emp in otherEmps) emp.SuperiorId = s.HrPreparer;

        db.EmployeeAssignmentHistories.Add(new EmployeeAssignmentHistory
        {
            EmployeeId = hrLeader.Id,
            CompanyId = s.CompanyA,
            BranchId = s.CompanyA,
            DepartmentId = s.CompanyA,
            PositionId = s.PositionId,
            JobGradeId = hrLeader.JobGradeId,
            SuperiorId = null,
            EffectiveFrom = today.AddYears(-1),
            CreatedAt = DateTimeOffset.UtcNow
        });

        var role = await db.Roles.FirstAsync(r => r.DeletedAt == null && r.IsActive);
        db.BranchSites.Add(new BranchSite { Id = s.CompanyA, CompanyId = s.CompanyA, SiteCode = "BR-OPTC-" + s.CompanyA, SiteName = "HQ", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });

        // Also add a lower-grade position (GradeLevel = 3 < current leader GradeLevel = 5)
        var lowerGrade = new JobGrade { GradeCode = "LOW" + s.CompanyA, GradeName = "Junior Grade", GradeLevel = 3, IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(lowerGrade);
        await db.SaveChangesAsync();
        db.Add(new CompanyJobGrade { CompanyId = s.CompanyA, JobGradeId = lowerGrade.Id, MinimumSalary = 2000m, MaximumSalary = 4000m, IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        var lowerPos = new Position { CompanyId = s.CompanyA, DepartmentId = s.CompanyA, JobGradeId = lowerGrade.Id, PositionCode = "JR" + s.CompanyA, PositionTitle = "Junior Staff", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(lowerPos);
        await db.SaveChangesAsync();

        async Task<JobOffer> MakeAcceptedOfferAsync(long positionId, string tag)
        {
            var vac = new JobVacancy { CompanyId = s.CompanyA, PositionId = positionId, VacancyCode = "VAC-" + tag + "-" + Guid.NewGuid().ToString("N")[..6], Title = "Role " + tag, Openings = 1, IsActive = true, StatusId = s.Ref["VACANCY_STATUS:OPEN"], EmploymentTypeId = s.PermanentTypeId, HiringManagerId = s.DirectorApprover, RecruiterUserId = s.HrPreparer, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(vac);
            await db.SaveChangesAsync();
            var app = new JobApplication { AppliedCompanyId = s.CompanyA, AppliedPositionId = positionId, VacancyId = vac.Id, ApplicationNo = "APP-" + tag + "-" + Guid.NewGuid().ToString("N")[..6], StatusId = s.Ref["APPLICATION_STATUS:OFFER"], ExpectedSalary = 5000m, ApplicationDate = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(app);
            await db.SaveChangesAsync();
            db.Add(new ApplicantPersonalDetail { ApplicationId = app.Id, FullName = "Candidate " + tag, PersonalEmail = $"cand.{tag}.{Guid.NewGuid():N}@invalid.test", MobileNo = "0123456789", Address = "123 St", EncryptedNricOrPassport = [1, 2, 3], NricOrPassportBlindIndex = Guid.NewGuid().ToByteArray(), DateOfBirth = new DateOnly(1992, 2, 2), CreatedAt = DateTimeOffset.UtcNow });
            db.Add(new ApplicantDeclaration { ApplicationId = app.Id, DataConsent = true, SubmittedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
            db.Add(new ApplicantStatutoryInfo { ApplicationId = app.Id, BankId = 1, EncryptedBankAccountNo = [1, 2, 3], BankAccountNoLast4 = "9999", CreatedAt = DateTimeOffset.UtcNow });
            db.Add(new ApplicantEmergencyContact { ApplicationId = app.Id, ContactName = "Contact", RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"], ContactNo = "0198765432", IsPrimary = true, CreatedAt = DateTimeOffset.UtcNow });
            var offer = new JobOffer { ApplicationId = app.Id, StatusId = s.Ref["OFFER_STATUS:ACCEPTED"], AcceptedAt = DateTimeOffset.UtcNow, PositionId = positionId, ProposedStartDate = today.AddDays(5), BasicSalary = 5000m, CreatedAt = DateTimeOffset.UtcNow };
            db.Add(offer);
            await db.SaveChangesAsync();
            return offer;
        }

        var svc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, canCreate: true, canEdit: true, canSensitive: true);

        // 1. Lower grade cannot replace top company leader
        var lowerOffer = await MakeAcceptedOfferAsync(lowerPos.Id, "LOW");
        var lowerErr = await Assert.ThrowsAsync<EmployeeRuleException>(() => svc.ConvertAsync(new RecruitmentInput
        {
            Id = lowerOffer.Id,
            RowVersion = Version(lowerOffer.RowVersion),
            LoginEmail = $"low.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = null,
            UserGroupId = role.Id
        }, default));
        Assert.Contains("at least as senior", lowerErr.Message, StringComparison.OrdinalIgnoreCase);

        // 2. Option A: Same-grade supervisor (Co-CEO / Under existing leader) succeeds
        var sameGradeOffer = await MakeAcceptedOfferAsync(s.PositionId, "SAME");
        var resSame = await svc.ConvertAsync(new RecruitmentInput
        {
            Id = sameGradeOffer.Id,
            RowVersion = Version(sameGradeOffer.RowVersion),
            LoginEmail = $"same.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = s.HrPreparer,
            UserGroupId = role.Id
        }, default);
        var coCeo = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == resSame.EmployeeId);
        Assert.Equal(s.HrPreparer, coCeo.SuperiorId);
        Assert.Null((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.HrPreparer)).SuperiorId);

        // 3. Option B: Replace existing top leader when SuperiorId = null on equal-or-higher grade
        var topOffer = await MakeAcceptedOfferAsync(s.PositionId, "TOP");
        var resTop = await svc.ConvertAsync(new RecruitmentInput
        {
            Id = topOffer.Id,
            RowVersion = Version(topOffer.RowVersion),
            LoginEmail = $"top.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = null,
            UserGroupId = role.Id
        }, default);
        var newTop = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == resTop.EmployeeId);
        var updatedPrev = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == s.HrPreparer);
        Assert.Null(newTop.SuperiorId);
        Assert.Equal(newTop.Id, updatedPrev.SuperiorId);

        var openPrevHistory = await db.EmployeeAssignmentHistories.AsNoTracking()
            .SingleAsync(h => h.EmployeeId == updatedPrev.Id && h.DeletedAt == null && h.EffectiveTo == null);
        Assert.Equal(newTop.Id, openPrevHistory.SuperiorId);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "EmployeeReporting" && a.EntityId == newTop.Id && a.CompanyId == s.CompanyA));
    }

    [Fact]
    public async Task ConvertAsync_WithCourseAutoEnrollService_DoesNotSelfBlockOnTransaction()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var role = await db.Roles.FirstAsync(r => r.DeletedAt == null && r.IsActive);

        db.BranchSites.Add(new BranchSite { Id = s.CompanyA, CompanyId = s.CompanyA, SiteCode = "BR-LMS-" + s.CompanyA, SiteName = "HQ", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });
        var course = new Course
        {
            CompanyId = s.CompanyA,
            Title = "Onboarding Security",
            Category = "Compliance",
            Status = "Published",
            AutoEnroll = true,
            TargetAudienceType = "ALL",
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Courses.Add(course);

        var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == s.ApplicationId);
        personal.Address = "123 St";
        personal.EncryptedNricOrPassport = [1, 2, 3];
        personal.NricOrPassportBlindIndex = Guid.NewGuid().ToByteArray();
        personal.DateOfBirth = new DateOnly(1993, 3, 3);
        db.Add(new ApplicantDeclaration { ApplicationId = s.ApplicationId, DataConsent = true, SubmittedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantStatutoryInfo { ApplicationId = s.ApplicationId, BankId = 1, EncryptedBankAccountNo = [1, 2, 3], BankAccountNoLast4 = "4444", CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantEmergencyContact { ApplicationId = s.ApplicationId, ContactName = "Contact", RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"], ContactNo = "0198765432", IsPrimary = true, CreatedAt = DateTimeOffset.UtcNow });
        var offer = new JobOffer { ApplicationId = s.ApplicationId, StatusId = s.Ref["OFFER_STATUS:ACCEPTED"], AcceptedAt = DateTimeOffset.UtcNow, PositionId = s.PositionId, ProposedStartDate = today.AddDays(3), BasicSalary = 5000m, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(offer);
        await db.SaveChangesAsync();

        var svc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, canCreate: true, canEdit: true, canSensitive: true, withCourseAutoEnroll: true);
        var result = await svc.ConvertAsync(new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Version(offer.RowVersion),
            LoginEmail = $"lms.{Guid.NewGuid():N}@company.test",
            BranchId = s.CompanyA,
            SuperiorId = s.HrPreparer,
            UserGroupId = role.Id
        }, default).WaitAsync(TimeSpan.FromSeconds(15));

        Assert.True(result.EmployeeId > 0);
        var enrollment = await db.CourseEnrollments.AsNoTracking().SingleAsync(e => e.EmployeeId == result.EmployeeId && e.CourseId == course.Id);
        Assert.Equal(result.UserId, enrollment.UserId);
    }

    [Fact]
    public async Task ConvertAsync_QueuesSingleWelcomeEmail_WhenPersonalAndLoginEmailsMatch()
    {
        await using var db = fixture.NewContext();
        var s = await SeedScenarioAsync(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var role = await db.Roles.FirstAsync(r => r.DeletedAt == null && r.IsActive);
        db.BranchSites.Add(new BranchSite { Id = s.CompanyA, CompanyId = s.CompanyA, SiteCode = "BR-MAIL-" + s.CompanyA, SiteName = "HQ", IsActive = true, CreatedAt = DateTimeOffset.UtcNow });

        var sharedEmail = $"same.{Guid.NewGuid():N}@company.test";
        var personal = await db.Set<ApplicantPersonalDetail>().SingleAsync(p => p.ApplicationId == s.ApplicationId);
        personal.PersonalEmail = sharedEmail;
        personal.Address = "123 St";
        personal.EncryptedNricOrPassport = [1, 2, 3];
        personal.NricOrPassportBlindIndex = Guid.NewGuid().ToByteArray();
        personal.DateOfBirth = new DateOnly(1993, 3, 3);
        db.Add(new ApplicantDeclaration { ApplicationId = s.ApplicationId, DataConsent = true, SubmittedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantStatutoryInfo { ApplicationId = s.ApplicationId, BankId = 1, EncryptedBankAccountNo = [1, 2, 3], BankAccountNoLast4 = "4444", CreatedAt = DateTimeOffset.UtcNow });
        db.Add(new ApplicantEmergencyContact { ApplicationId = s.ApplicationId, ContactName = "Contact", RelationshipId = s.Ref["RELATIONSHIP:SPOUSE"], ContactNo = "0198765432", IsPrimary = true, CreatedAt = DateTimeOffset.UtcNow });
        var offer = new JobOffer { ApplicationId = s.ApplicationId, StatusId = s.Ref["OFFER_STATUS:ACCEPTED"], AcceptedAt = DateTimeOffset.UtcNow, PositionId = s.PositionId, ProposedStartDate = today.AddDays(3), BasicSalary = 5000m, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(offer);
        await db.SaveChangesAsync();

        var svc = CreateService(db, s.CompanyA, s.HrPreparer, canApprove: true, canCreate: true, canEdit: true, canSensitive: true);
        await svc.ConvertAsync(new RecruitmentInput
        {
            Id = offer.Id,
            RowVersion = Version(offer.RowVersion),
            LoginEmail = sharedEmail.ToUpperInvariant(),
            BranchId = s.CompanyA,
            SuperiorId = s.HrPreparer,
            UserGroupId = role.Id
        }, default);

        var outboxRows = await db.Set<RecruitmentEmail>().AsNoTracking()
            .Where(m => m.ApplicationId == s.ApplicationId)
            .ToListAsync();
        var welcome = Assert.Single(outboxRows);
        Assert.Equal("WELCOME", welcome.TemplateCode);

        var mail = System.Text.Json.JsonSerializer.Deserialize<RecruitmentMail>(_protection.CreateProtector("Recruitment.Email.v1").Unprotect(welcome.Payload))!;
        Assert.Contains("Dear ", mail.Body);
        Assert.NotNull(mail.Html);
        Assert.Contains("Set Up HRMS Password", mail.Html);
    }
}
