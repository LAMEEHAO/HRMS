using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Pages.Leave;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HRMS.Tests;

public sealed class QaAuditRemainingFixesTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long _seed = 3100000;

    [Fact]
    public async Task LeaveRecord_denies_unauthorized_user_and_scopes_AvailableYears_to_current_company()
    {
        await using var db = fixture.NewContext();
        var id = Interlocked.Add(ref _seed, 100);
        var now = DateTimeOffset.UtcNow;

        var coA = new Company { CompanyCode = "LRA" + id, CompanyName = "Leave Record Co A", IsActive = true, CreatedAt = now };
        var coB = new Company { CompanyCode = "LRB" + id, CompanyName = "Leave Record Co B", IsActive = true, CreatedAt = now };
        db.AddRange(coA, coB);
        await db.SaveChangesAsync();

        var empA = new Employee { CompanyId = coA.Id, EmployeeNo = "LRA-" + id, FullName = "ALICE A", IsActive = true, CreatedAt = now };
        var empB = new Employee { CompanyId = coB.Id, EmployeeNo = "LRB-" + id, FullName = "BOB B", IsActive = true, CreatedAt = now };
        db.AddRange(empA, empB);
        await db.SaveChangesAsync();

        var userA = new UserAccount { EmployeeId = empA.Id, Email = $"lra{id}@example.test", PasswordHash = "x", IsActive = true, CreatedAt = now };
        var userB = new UserAccount { EmployeeId = empB.Id, Email = $"lrb{id}@example.test", PasswordHash = "x", IsActive = true, CreatedAt = now };
        db.AddRange(userA, userB);
        await db.SaveChangesAsync();

        db.LeaveApplications.AddRange(
            new LeaveApplication
            {
                CompanyId = coA.Id,
                UserId = userA.Id.ToString(),
                EmployeeName = empA.FullName,
                LeaveType = "Annual",
                FromDate = new DateTime(2024, 5, 1),
                ToDate = new DateTime(2024, 5, 1),
                Days = 1m,
                Reason = "Vacation",
                Status = "Approved",
                SubmittedAt = now.DateTime
            },
            new LeaveApplication
            {
                CompanyId = coB.Id,
                UserId = userB.Id.ToString(),
                EmployeeName = empB.FullName,
                LeaveType = "Annual",
                FromDate = new DateTime(2019, 3, 1),
                ToDate = new DateTime(2019, 3, 1),
                Days = 1m,
                Reason = "Foreign company year",
                Status = "Approved",
                SubmittedAt = now.DateTime
            });
        await db.SaveChangesAsync();

        HttpContext BuildHttp(string role, long companyId) => new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userA.Id.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim(CompanyClaims.CompanyId, companyId.ToString())
            ], "Test"))
        };

        var deniedPage = new LeaveRecordModel(db, new FixedScope(coA.Id), new AllowNav(allowLeaveRecords: false))
        {
            PageContext = new PageContext { HttpContext = BuildHttp("EMPLOYEE", coA.Id) }
        };
        Assert.IsType<ForbidResult>(await deniedPage.OnGetAsync());

        var allowedPage = new LeaveRecordModel(db, new FixedScope(coA.Id), new AllowNav(allowLeaveRecords: true))
        {
            PageContext = new PageContext { HttpContext = BuildHttp("HR_MANAGER", coA.Id) }
        };
        Assert.IsType<PageResult>(await allowedPage.OnGetAsync());
        Assert.Contains(2024, allowedPage.AvailableYears);
        Assert.DoesNotContain(2019, allowedPage.AvailableYears);
    }

    [Fact]
    public async Task RecalculateCarryForward_does_not_inflate_balance_after_clamp_and_reelection()
    {
        var isolated = new SqlServerFixture();
        await isolated.InitializeAsync();
        try
        {
            await using var db = isolated.NewContext();
            await db.Database.OpenConnectionAsync();
            await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveMergedBranchSetup',@value=1; CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY);");
            foreach (var script in new[]
            {
                "Leave/143_LeaveAccrualTransactions.sql",
                "Leave/179_MergedLeaveAccountingCompatibility.sql",
                "Leave/181_LeaveCarryForwardElections.sql",
                "Leave/StoredProcedures/Leave/EntitledLeavesCalcRules.sql",
                "Leave/StoredProcedures/Leave/03_LeaveBalanceProcedures.sql",
                "227_FixLeaveCarryForwardTotals.sql"
            })
            {
                var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database", script));
                foreach (var batch in Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(x => !string.IsNullOrWhiteSpace(x)))
                    await db.Database.ExecuteSqlRawAsync(batch);
            }
            var id = Interlocked.Add(ref _seed, 100);
            var now = DateTimeOffset.UtcNow;

            var co = new Company { CompanyCode = "CFQ" + id, CompanyName = "Carry Clamp Co", IsActive = true, CreatedAt = now };
            db.Add(co);
            await db.SaveChangesAsync();
            var emp = new Employee { CompanyId = co.Id, EmployeeNo = "CFQ-" + id, FullName = "CARRY TESTER", DateOfJoining = new DateOnly(2020, 1, 1), IsActive = true, CreatedAt = now };
            var lt = new LeaveType { CompanyId = co.Id, Name = "Annual " + id, IsPaid = true, IsActive = true, DefaultDays = 12, AccrualMethod = "Upfront", CarryForwardAllowed = true, MaxCarryForwardDays = 5 };
            db.AddRange(emp, lt);
            await db.SaveChangesAsync();

            db.FiscalYearSettings.Add(new FiscalYearSetting
            {
                CompanyId = co.Id,
                CarryElectionEnabled = true,
                CarryDefaultChoice = "Forfeit"
            });
            await db.SaveChangesAsync();

            var svc = new LeaveBalanceService(db, new LeaveYearService(db));
            await svc.EnsureBalancesAsync(emp.Id, 2025);
            var prev = await db.LeaveBalances.SingleAsync(b => b.EmployeeID == emp.Id && b.LeaveTypeID == lt.LeaveTypeID && b.Year == 2025);
            prev.TotalDays = 12;
            prev.UsedDays = 4; // 8 unused, cap 5
            await db.SaveChangesAsync();

            await svc.EnsureBalancesAsync(emp.Id, 2026);
            var next = await db.LeaveBalances.SingleAsync(b => b.EmployeeID == emp.Id && b.LeaveTypeID == lt.LeaveTypeID && b.Year == 2026);
            Assert.Equal(12m, next.TotalDays);
            Assert.Equal(0m, next.CarriedForwardDays);

            // Elect Carry -> +5 carry => 17 TotalDays
            var election = new LeaveCarryForwardElection
            {
                CompanyId = co.Id,
                EmployeeId = emp.Id,
                LeaveTypeId = lt.LeaveTypeID,
                FromYear = 2025,
                Choice = "Carry",
                ElectedAt = now.UtcDateTime,
                UnusedDays = 8,
                CapDays = 5
            };
            db.LeaveCarryForwardElections.Add(election);
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RecalculateCarryForward @Year = {2026}, @CompanyId = {co.Id}, @EmployeeId = {emp.Id}");
            await db.Entry(next).ReloadAsync();
            Assert.Equal(5m, next.CarriedForwardDays);
            Assert.Equal(17m, next.TotalDays);

            // Consume 15 days so Forfeit clamp kicks in (UsedDays = 15 > accrued 12)
            next.UsedDays = 15m;
            election.Choice = "Forfeit";
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RecalculateCarryForward @Year = {2026}, @CompanyId = {co.Id}, @EmployeeId = {emp.Id}");
            await db.Entry(next).ReloadAsync();
            Assert.Equal(0m, next.CarriedForwardDays);
            Assert.Equal(15m, next.TotalDays); // Clamped to UsedDays

            // Flip back to Carry -> must recompute back to exact 17, NOT 15 + 5 = 20!
            election.Choice = "Carry";
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.usp_RecalculateCarryForward @Year = {2026}, @CompanyId = {co.Id}, @EmployeeId = {emp.Id}");
            await db.Entry(next).ReloadAsync();
            Assert.Equal(5m, next.CarriedForwardDays);
            Assert.Equal(17m, next.TotalDays);
        }
        finally
        {
            await isolated.DisposeAsync();
        }
    }

    [Fact]
    public async Task ApprovalNotifier_sends_applicant_status_links_not_approver_links()
    {
        await using var db = fixture.NewContext();
        var id = Interlocked.Add(ref _seed, 100);
        var now = DateTimeOffset.UtcNow;

        var co = new Company { CompanyCode = "AN" + id, CompanyName = "Notifier Co", IsActive = true, CreatedAt = now };
        var applicantEmp = new Employee { Company = co, EmployeeNo = "AP-" + id, FullName = "APPLICANT USER", IsActive = true, CreatedAt = now };
        var approverEmp = new Employee { Company = co, EmployeeNo = "AV-" + id, FullName = "APPROVER USER", IsActive = true, CreatedAt = now };
        var role = new Role { RoleCode = "HR_MGR_" + id, RoleName = "HR Manager", IsActive = true, CreatedAt = now };
        db.AddRange(co, applicantEmp, approverEmp, role);
        await db.SaveChangesAsync();

        var applicantUser = new UserAccount { EmployeeId = applicantEmp.Id, Email = $"app{id}@example.test", PasswordHash = "x", IsActive = true, CreatedAt = now };
        var approverUser = new UserAccount { EmployeeId = approverEmp.Id, Email = $"apr{id}@example.test", PasswordHash = "x", IsActive = true, CreatedAt = now };
        db.AddRange(applicantUser, approverUser);
        await db.SaveChangesAsync();

        db.UserRoles.Add(new UserRole { UserId = approverUser.Id, CompanyId = co.Id, RoleId = role.Id, IsPrimary = true, ValidFrom = new DateOnly(2020, 1, 1) });
        await db.SaveChangesAsync();

        var protection = new EphemeralDataProtectionProvider();
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.example.com"
        }).Build());
        var messaging = new RecruitmentMessaging(db, protection, settings, templates: EmailTemplateTestSetup.Renderer(db));
        var notifier = new ApprovalNotifier(db, messaging, NullLogger<ApprovalNotifier>.Instance);

        var cases = new[]
        {
            (Code: ApprovalProcess.Leave, Name: "Leave", ExpectedPath: "/Leave/MyLeave", ForbiddenPath: "/Leave/LeaveApproval"),
            (Code: ApprovalProcess.LeaveCancellation, Name: "Leave cancellation", ExpectedPath: "/Leave/MyLeave#leave-history", ForbiddenPath: "/Approvals/ClaimApproval"),
            (Code: ApprovalProcess.Claim, Name: "Claim", ExpectedPath: "/Payroll/MyClaims", ForbiddenPath: "/Approvals/MyApprovals"),
            (Code: ApprovalProcess.Overtime, Name: "Overtime", ExpectedPath: "/Payroll/OvertimeClaim", ForbiddenPath: "/Approvals/MyApprovals"),
            (Code: ApprovalProcess.Bonus, Name: "Bonus", ExpectedPath: "/Payroll/MyPayroll", ForbiddenPath: "/Approvals/MyApprovals")
        };

        var protector = protection.CreateProtector("Recruitment.Email.v1");
        foreach (var (code, name, expectedPath, forbiddenPath) in cases)
        {
            var req = new ApprovalFlowRequest
            {
                CompanyId = co.Id,
                ProcessCode = code,
                EntityId = id + Array.IndexOf(cases, (code, name, expectedPath, forbiddenPath)),
                ApplicantUserId = applicantUser.Id,
                ApplicantEmployeeId = applicantEmp.Id,
                Summary = $"{name} request summary",
                CurrentLevel = 1,
                SubmittedAt = now.UtcDateTime.AddSeconds(reqOffset(code))
            };
            await notifier.ApplicantAsync(req, approved: true, comment: "Approved", processName: name, default);
            await db.SaveChangesAsync();

            var emailRow = await db.Set<RecruitmentEmail>().AsNoTracking()
                .SingleAsync(e => e.CompanyId == co.Id && e.TemplateCode == "APPROVAL_DECIDED" && e.DeduplicationKey.Contains($":{code}:{req.EntityId}:"));
            var mail = JsonSerializer.Deserialize<RecruitmentMail>(Encoding.UTF8.GetString(protector.Unprotect(emailRow.Payload)))!;
            Assert.Contains(expectedPath, mail.Body);
            Assert.DoesNotContain(forbiddenPath, mail.Body);
        }

        // Approver notice still keeps approver link
        var step = new ApprovalFlowRequestStep { LevelOrder = 1, LevelName = "HR", AssignedUserId = approverUser.Id, RoleCode = role.RoleCode };
        var leaveReq = new ApprovalFlowRequest
        {
            CompanyId = co.Id,
            ProcessCode = ApprovalProcess.Leave,
            EntityId = id + 99,
            ApplicantUserId = applicantUser.Id,
            ApplicantEmployeeId = applicantEmp.Id,
            Summary = "Leave approval check",
            CurrentLevel = 1,
            SubmittedAt = now.UtcDateTime,
            Steps = [step]
        };
        await notifier.ApproversAsync(leaveReq, step, "Leave", default);
        await db.SaveChangesAsync();

        var approverEmail = await db.Set<RecruitmentEmail>().AsNoTracking()
            .SingleAsync(e => e.CompanyId == co.Id && e.TemplateCode == "APPROVAL_REQUIRED" && e.DeduplicationKey.Contains($":{ApprovalProcess.Leave}:{leaveReq.EntityId}:"));
        var approverMail = JsonSerializer.Deserialize<RecruitmentMail>(Encoding.UTF8.GetString(protector.Unprotect(approverEmail.Payload)))!;
        Assert.Contains("/Leave/LeaveApproval", approverMail.Body);
        Assert.DoesNotContain("/Leave/MyLeave", approverMail.Body);

        leaveReq.ProcessCode = ApprovalProcess.LeaveCancellation;
        await notifier.ApproversAsync(leaveReq, step, "Leave cancellation", default);
        await db.SaveChangesAsync();

        var cancellationEmail = await db.Set<RecruitmentEmail>().AsNoTracking()
            .SingleAsync(e => e.CompanyId == co.Id && e.TemplateCode == "APPROVAL_REQUIRED"
                && e.DeduplicationKey.Contains($":{ApprovalProcess.LeaveCancellation}:{leaveReq.EntityId}:"));
        var cancellationMail = JsonSerializer.Deserialize<RecruitmentMail>(
            Encoding.UTF8.GetString(protector.Unprotect(cancellationEmail.Payload)))!;
        Assert.Contains("/Leave/LeaveApproval#cancellation-requests", cancellationMail.Body);
        Assert.DoesNotContain("/Approvals/ClaimApproval", cancellationMail.Body);

        static int reqOffset(string code) => code switch
        {
            ApprovalProcess.Leave => 1,
            ApprovalProcess.Claim => 2,
            ApprovalProcess.Overtime => 3,
            _ => 4
        };
    }

    [Fact]
    public async Task Interviews_booking_url_uses_configured_PublicBaseUrl_never_Request_Host()
    {
        await using var db = fixture.NewContext();
        var id = Interlocked.Add(ref _seed, 100);
        var now = DateTimeOffset.UtcNow;

        var co = new Company { CompanyCode = "IVQ" + id, CompanyName = "Interview Host Co", IsActive = true, Timezone = "Asia/Kuala_Lumpur" };
        db.Add(co);
        await db.SaveChangesAsync();
        var dept = new Department { CompanyId = co.Id, DepartmentCode = "D" + id, DepartmentName = "Dept", IsActive = true };
        var pos = new Position { CompanyId = co.Id, Department = dept, PositionCode = "P" + id, PositionTitle = "Dev", IsActive = true };
        var hr = new Employee { CompanyId = co.Id, EmployeeNo = "IVHR-" + id, FullName = "HR INTERVIEWER", IsActive = true };
        db.AddRange(dept, pos, hr);
        await db.SaveChangesAsync();
        var hrUser = new UserAccount { EmployeeId = hr.Id, Email = $"ivhr{id}@example.test", PasswordHash = "x", IsActive = true, CreatedAt = now };
        db.Add(hrUser);
        await db.SaveChangesAsync();

        foreach (var (type, codes) in new Dictionary<string, string[]>
        {
            ["APPLICATION_STATUS"] = ["READY_FOR_INTERVIEW", "INTERVIEW"],
            ["INTERVIEW_STATUS"] = ["SCHEDULED", "PENDING_SLOT_SELECTION"],
            ["VACANCY_STATUS"] = ["OPEN"]
        })
        {
            var rt = await db.ReferenceTypes.SingleOrDefaultAsync(t => t.TypeCode == type)
                ?? db.Add(new ReferenceType { TypeCode = type, Name = type, IsActive = true }).Entity;
            await db.SaveChangesAsync();
            foreach (var c in codes)
            {
                if (!await db.ReferenceValues.AnyAsync(r => r.ReferenceTypeId == rt.Id && r.ValueCode == c && r.CompanyId == null))
                    db.Add(new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = c, ValueName = c, IsActive = true });
            }
            await db.SaveChangesAsync();
        }

        var openId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "VACANCY_STATUS" && r.ValueCode == "OPEN").Select(r => r.Id).SingleAsync();
        var readyAppId = await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "APPLICATION_STATUS" && r.ValueCode == "READY_FOR_INTERVIEW").Select(r => r.Id).SingleAsync();

        var vac = new JobVacancy { CompanyId = co.Id, PositionId = pos.Id, VacancyCode = "VAC-" + id, Title = "Developer", IsActive = true, Openings = 1, StatusId = openId, RecruiterUserId = hrUser.Id };
        db.Add(vac);
        await db.SaveChangesAsync();
        var app = new JobApplication { AppliedCompanyId = co.Id, AppliedPositionId = pos.Id, VacancyId = vac.Id, ApplicationNo = "APP-" + id, StatusId = readyAppId, ApplicationDate = now };
        db.Add(app);
        await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail { ApplicationId = app.Id, FullName = "CANDIDATE ONE", PersonalEmail = $"cand{id}@example.test", MobileNo = "0123456789" });
        await db.SaveChangesAsync();

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, hrUser.Id.ToString()),
                new Claim(CompanyClaims.CompanyId, co.Id.ToString()),
                new Claim(ClaimTypes.Role, "HR_MANAGER")
            ], "Test"))
        };
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("evil.attacker.invalid");

        var http = new FixedHttp { HttpContext = httpContext };
        var companyCtx = new CurrentCompanyContext(http);
        var audit = new HrmsAuditWriter(db, http);
        var clock = new CompanyTimeService(db, companyCtx);
        var nav = new AllowNav(true, true);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, companyCtx, new SystemParameterService(db, companyCtx));
        var security = new RecruitmentSecurity(db, nav, http, companyCtx, new CompanyContextService(db));
        var protection = new EphemeralDataProtectionProvider();
        var personal = PersonalDataProtector.CreateForStandaloneVerifier(protection, new TestEnvironment());

        // Unconfigured PublicBaseUrl must fail without creating an orphaned interview row
        var unconfiguredSettings = new RecruitmentSettings(db, new ConfigurationBuilder().Build());
        var unconfiguredSvc = new RecruitmentService(db, lifecycle, audit, personal, null!, security, new RecruitmentMessaging(db, protection, unconfiguredSettings), unconfiguredSettings, clock);
        var unconfiguredPage = new InterviewsModel(db, unconfiguredSvc, security, nav, clock, protection, personal, settings: unconfiguredSettings)
        {
            PageContext = new PageContext { HttpContext = httpContext },
            Schedule = new RecruitmentInput { ApplicationId = app.Id, LeadInterviewerId = hr.Id, InterviewerIds = [hr.Id], InterviewMode = "VIRTUAL" }
        };
        Assert.IsType<PageResult>(await unconfiguredPage.OnPostScheduleAsync("invite", default));
        Assert.Equal(0, await db.Set<ApplicationInterview>().CountAsync(i => i.ApplicationId == app.Id));

        // Configured PublicBaseUrl must be used regardless of spoofed Request.Host
        var configuredSettings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Recruitment:PublicBaseUrl"] = "https://hrms.example.com"
        }).Build());
        var messaging = new RecruitmentMessaging(db, protection, configuredSettings, templates: EmailTemplateTestSetup.Renderer(db));
        var svc = new RecruitmentService(db, lifecycle, audit, personal, null!, security, messaging, configuredSettings, clock);
        var page = new InterviewsModel(db, svc, security, nav, clock, protection, personal, settings: configuredSettings)
        {
            PageContext = new PageContext { HttpContext = httpContext },
            Schedule = new RecruitmentInput { ApplicationId = app.Id, LeadInterviewerId = hr.Id, InterviewerIds = [hr.Id], InterviewMode = "VIRTUAL" }
        };

        var result = await page.OnPostScheduleAsync("invite", default);
        Assert.IsType<RedirectToPageResult>(result);

        var queued = await db.Set<RecruitmentEmail>().AsNoTracking().SingleAsync(e => e.CompanyId == co.Id && e.TemplateCode == "INTERVIEW_INVITATION");
        var mail = JsonSerializer.Deserialize<RecruitmentMail>(Encoding.UTF8.GetString(protection.CreateProtector("Recruitment.Email.v1").Unprotect(queued.Payload)))!;
        Assert.Contains("https://hrms.example.com/Recruitment/InterviewSchedule?token=", mail.Body);
        Assert.DoesNotContain("evil.attacker.invalid", mail.Body);
    }

    private sealed class FixedHttp : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    private sealed class FixedScope(long id) : ICurrentCompanyContext { public long? CompanyId => id; public long RequireCompanyId() => id; }

    private sealed class AllowNav(bool allowLeaveRecords, bool scheduler = false) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? roleCode) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult<RoleDashboardDefinition?>(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));

        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken cancellationToken = default)
        {
            if (string.Equals(slug, "leave-records", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<ModuleAccess?>(allowLeaveRecords
                    ? new ModuleAccess(1, "LEAVE_RECORDS", "Leave Record", "leave-records", "Leave", false, false, false, false, false, false, "COMPANY")
                    : null);
            }
            return Task.FromResult<ModuleAccess?>(new ModuleAccess(1, "TEST", "Test", slug!, "Recruitment", scheduler, scheduler, false, true, false, true, "COMPANY"));
        }

        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
