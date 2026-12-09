using System.Security.Claims;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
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
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeImportTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private readonly HostEnvironment environment = new();
    private sealed class HostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "employee-import-tests-" + Guid.NewGuid());
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class Http : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    private sealed class Navigation : INavigationPermissionService
    {
        public bool CanAddEmployees { get; set; } = true;
        public string Scope { get; set; } = "COMPANY";
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? code) => SystemRoleCodes.Contains(code ?? "");
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal u, string? slug, CancellationToken ct = default) => Task.FromResult<ModuleAccess?>(new(1, "EMPLOYEE_LIST", "Employee List", slug!, "Employee", CanAddEmployees, false, false, false, false, false, DataScope: Scope));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal u, CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(new Dictionary<long, ModuleAccess>());
    }
    private sealed record Seed(long Company, long ForeignCompany, long Actor, long OtherActor, long Supervisor, string SupervisorNo, long Branch, long Position, long Group);
    private sealed record Bundle(EmployeeImportService Service, EmployeeCreationService Creation, Http Http, Navigation Nav, RecordingEmailSender Sender);
    private async Task<Seed> SeedAsync(HrmsDbContext db)
    {
        var key = Guid.NewGuid().ToString("N")[..10]; var now = DateTimeOffset.UtcNow;
        var co = new Company { CompanyCode = "I" + key, CompanyName = "Fictional import company", Timezone = "Asia/Kuala_Lumpur", IsActive = true, CreatedAt = now };
        var foreign = new Company { CompanyCode = "F" + key, CompanyName = "Other import company", IsActive = true, CreatedAt = now };
        db.AddRange(co, foreign); await db.SaveChangesAsync();
        var site = new BranchSite { CompanyId = co.Id, SiteCode = "HQ", SiteName = "Main site", IsActive = true, CreatedAt = now };
        var dep = new Department { CompanyId = co.Id, DepartmentCode = "D" + key, DepartmentName = "Import team", IsActive = true, CreatedAt = now };
        var grade = new JobGrade { GradeCode = "G" + key, GradeName = "Grade", GradeLevel = 10, IsActive = true, CreatedAt = now };
        db.AddRange(site, dep, grade); await db.SaveChangesAsync();
        var position = new Position { CompanyId = co.Id, DepartmentId = dep.Id, JobGradeId = grade.Id, PositionCode = "ENGINEER", PositionTitle = "Engineer", IsActive = true, CreatedAt = now };
        db.Add(new CompanyJobGrade { CompanyId = co.Id, JobGradeId = grade.Id, IsActive = true, CreatedAt = now }); db.Add(position); await db.SaveChangesAsync();
        var supervisor = new Employee { CompanyId = co.Id, EmployeeNo = key + "BOSS", FullName = "Fictional supervisor", BranchId = site.Id, PositionId = position.Id, DepartmentId = dep.Id, JobGradeId = grade.Id, IsActive = true, DateOfJoining = new(2020, 1, 1), CreatedAt = now };
        db.Add(supervisor); await db.SaveChangesAsync();
        var actor = new UserAccount { EmployeeId = supervisor.Id, Email = key + "@example.invalid", IsActive = true, PasswordHash = "unused", CreatedAt = now };
        var other = new UserAccount { Email = key + "other@example.invalid", IsActive = true, PasswordHash = "unused", CreatedAt = now };
        var group = new Role { RoleCode = "IMPORT_" + key, RoleName = "Import staff", IsActive = true, CreatedAt = now }; db.AddRange(actor, other, group); await db.SaveChangesAsync();
        foreach (var (type, code) in new[] { ("EMPLOYMENT_TYPE", "FULL_TIME"), ("EMPLOYMENT_STATUS", "PROBATION"), ("EMPLOYMENT_STATUS", "CONFIRMED"), ("SALARY_TYPE", "MONTHLY") })
        {
            var rt = await db.ReferenceTypes.SingleOrDefaultAsync(x => x.TypeCode == type);
            if (rt == null) { rt = new() { TypeCode = type, Name = type, IsActive = true, CreatedAt = now }; db.Add(rt); await db.SaveChangesAsync(); }
            if (!await db.ReferenceValues.AnyAsync(x => x.ReferenceTypeId == rt.Id && x.ValueCode == code && x.CompanyId == null))
                db.Add(new ReferenceValue { ReferenceTypeId = rt.Id, ValueCode = code, ValueName = code, IsActive = true, CreatedAt = now });
        }
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_import_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_import_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_import_numbers)');
            """);
        return new(co.Id, foreign.Id, actor.Id, other.Id, supervisor.Id, supervisor.EmployeeNo!, site.Id, position.Id, group.Id);
    }
    private Bundle Services(HrmsDbContext db, Seed s, Navigation? nav = null, IHrmsAuditWriter? overrideAudit = null, INavigationPermissionService? actualNavigation = null)
    {
        var http = new Http { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, s.Actor.ToString()), new Claim(CompanyClaims.CompanyId, s.Company.ToString()), new Claim(ClaimTypes.Role, "HR_MANAGER") }, "Test")) } };
        var current = new CurrentCompanyContext(http); var audit = overrideAudit ?? new HrmsAuditWriter(db, http); var parameters = new SystemParameterService(db, current); var time = new CompanyTimeService(db, current);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, current, parameters, time); nav ??= new(); var effectiveNavigation = actualNavigation ?? nav; var groups = new UserGroupGrantService(db, effectiveNavigation, http);
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(protection, environment);
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, parameters, SqlServerFixture.Hasher, groups, courseAccess: new CourseAccessService(db, effectiveNavigation, current, audit));
        var sender = new RecordingEmailSender();
        var reset = new PasswordResetService(db, SqlServerFixture.Hasher, Options.Create(new AuthenticationOptions()));
        var settings = new RecruitmentSettings(db, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Recruitment:PublicBaseUrl"] = "https://fictional.example.invalid" }).Build());
        var links = new PasswordLinkService(db, reset, sender, settings, NullLogger<PasswordLinkService>.Instance);
        return new(new(db, new(effectiveNavigation), creation, lifecycle, groups, protection, http, audit, links), creation, http, nav, sender);
    }
    private static int _nricSeq;
    private static string[] Row(Seed s, string suffix = "A")
    {
        var seq = Interlocked.Increment(ref _nricSeq);
        var tail = (1000 + (seq % 8999)).ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
        var row = EmployeeImportWorkbookTests.Cells("99020514" + tail);
        row[0] += suffix;
        row[4] = s.SupervisorNo;
        return row;
    }
    private static async Task<Guid> Upload(Bundle b, params string[][] rows) => await b.Service.UploadAsync("employees.xlsx", new MemoryStream(EmployeeImportWorkbookTests.Book(rows)), default);
    private static string Version(EmployeeImportPreview preview) => Convert.ToBase64String(preview.Batch.RowVersion);

    [Fact]
    public async Task Preview_is_encrypted_and_read_only_then_confirmation_creates_salary_assignment_and_audits_exactly_once()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var rows = new[] { Row(s), Row(s, "B") };
        var count = await db.Employees.CountAsync(); var salaries = await db.Set<EmployeeSalaryHistory>().CountAsync(); var users = await db.Users.CountAsync();
        var id = await Upload(b, rows); var preview = await b.Service.PreviewAsync(id, default); Assert.True(preview.CanConfirm); Assert.Equal(2, preview.Rows.Count);
        Assert.Equal(count, await db.Employees.CountAsync()); Assert.Equal(salaries, await db.Set<EmployeeSalaryHistory>().CountAsync()); Assert.Equal(users, await db.Users.CountAsync()); Assert.Empty(b.Sender.Messages);
        Assert.DoesNotContain(rows[0][11], Encoding.UTF8.GetString(preview.Batch.ProtectedPayload!));
        var course = new Course { CompanyId = s.Company, Title = "Import onboarding", Status = "Published", AutoEnroll = true, TargetAudienceType = "ALL", CreatedAt = DateTimeOffset.UtcNow };
        db.Courses.Add(course); await db.SaveChangesAsync();
        var results = await b.Service.ConfirmAsync(id, Version(preview), true, default); Assert.Equal(2, results.Count);
        Assert.Equal(2, await db.CourseEnrollments.CountAsync(x => x.CourseId == course.Id));
        Assert.Equal(count + 2, await db.Employees.CountAsync()); Assert.Equal(salaries + 2, await db.Set<EmployeeSalaryHistory>().CountAsync()); Assert.Equal(users, await db.Users.CountAsync());
        foreach (var result in results)
        {
            var e = await db.Employees.SingleAsync(x => x.Id == result.EmployeeId); Assert.Equal(s.Company, e.CompanyId); Assert.Equal(s.Position, e.PositionId);
            Assert.Single(await db.EmployeeAssignmentHistories.Where(x => x.EmployeeId == e.Id).ToListAsync());
            var salary = Assert.Single(await db.Set<EmployeeSalaryHistory>().Where(x => x.EmployeeId == e.Id).ToListAsync()); Assert.Equal(3500.25m, salary.BasicSalary);
            var audit = await db.AuditLogs.SingleAsync(x => x.EntityType == "Employee" && x.EntityId == e.Id); Assert.Equal(s.Actor, audit.UserId); Assert.Equal(s.Company, audit.CompanyId); Assert.Contains("EMPLOYEE_EXCEL_IMPORT", audit.MetadataJson);
        }
        var done = await b.Service.PreviewAsync(id, default); Assert.Equal("Completed", done.Batch.Status); Assert.Null(done.Batch.ProtectedPayload);
        var replay = await b.Service.ConfirmAsync(id, Version(preview), true, default); Assert.Equal(results.Select(x => x.EmployeeId), replay.Select(x => x.EmployeeId)); Assert.Equal(count + 2, await db.Employees.CountAsync());
        Assert.Equal(2, await db.CourseEnrollments.CountAsync(x => x.CourseId == course.Id));
        var logs = string.Join(" ", await db.AuditLogs.Where(x => x.CompanyId == s.Company).Select(x => x.MetadataJson).ToArrayAsync()); Assert.DoesNotContain(rows[0][11], logs); Assert.DoesNotContain(rows[0][14], logs);
    }
    [Fact]
    public async Task Optional_logins_use_real_email_grantable_group_and_send_setup_after_commit_only()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var row = Row(s); row[31] = Guid.NewGuid() + "@example.invalid"; row[32] = (await db.Roles.SingleAsync(x => x.Id == s.Group)).RoleCode;
        var id = await Upload(b, row); Assert.Empty(b.Sender.Messages); var preview = await b.Service.PreviewAsync(id, default); Assert.True(preview.CanConfirm);
        var result = Assert.Single(await b.Service.ConfirmAsync(id, Version(preview), true, default)); Assert.NotNull(result.UserId); var user = await db.Users.SingleAsync(x => x.Id == result.UserId); Assert.Equal(result.EmployeeId, user.EmployeeId); Assert.True(user.MustChangePassword); Assert.Equal(row[31], user.Email);
        Assert.Single(b.Sender.Messages); Assert.Equal(row[31], b.Sender.Messages[0].To); await b.Service.ConfirmAsync(id, Version(preview), true, default); Assert.Single(b.Sender.Messages);
    }
    [Fact]
    public async Task Duplicate_identity_email_and_invalid_rows_block_the_entire_batch()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var a = Row(s); var second = Row(s, "B"); second[11] = a[11].ToLowerInvariant(); a[31] = second[31] = Guid.NewGuid() + "@example.invalid"; a[32] = second[32] = (await db.Roles.SingleAsync(x => x.Id == s.Group)).RoleCode;
        var before = await db.Employees.CountAsync(); var id = await Upload(b, a, second); var preview = await b.Service.PreviewAsync(id, default); Assert.False(preview.CanConfirm); Assert.All(preview.Rows, row => Assert.Contains(row.Errors, e => e.Contains("Identity is repeated"))); Assert.All(preview.Rows, row => Assert.Contains(row.Errors, e => e.Contains("email is repeated")));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(preview), true, default)); Assert.Equal(before, await db.Employees.CountAsync());
    }
    [Fact]
    public async Task Existing_identity_and_stale_reference_data_are_revalidated_at_confirmation()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var row = Row(s); var id = await Upload(b, row); var preview = await b.Service.PreviewAsync(id, default); Assert.True(preview.CanConfirm);
        await db.Positions.Where(x => x.Id == s.Position).ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, false));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(preview), true, default)); Assert.Empty(await db.Employees.Where(x => x.CompanyId == s.Company && x.FullName == EmployeeFieldValidation.NormalizeUpper(row[0])).ToListAsync());
        await db.Positions.Where(x => x.Id == s.Position).ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, true)); db.ChangeTracker.Clear();
        await b.Service.ConfirmAsync(id, Version(preview), true, default); var another = await Upload(b, row); var duplicate = await b.Service.PreviewAsync(another, default); Assert.False(duplicate.CanConfirm); Assert.Contains(duplicate.Rows[0].Errors, e => e.Contains("existing employee"));
    }
    [Theory]
    [InlineData(false, "COMPANY")][InlineData(true, "SELF")][InlineData(true, "TEAM")]
    public async Task Missing_employee_list_create_or_company_scope_denies_all_operations(bool canAddEmployees, string scope)
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s, new Navigation { CanAddEmployees = canAddEmployees, Scope = scope });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.TemplateAsync(default)); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Upload(b, Row(s))); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.HistoryAsync(default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.ConfirmAsync(Guid.NewGuid(), "", true, default)); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.CancelAsync(Guid.NewGuid(), "", default));
        var page = new EmployeeImportModel(b.Service, b.Nav) { PageContext = new PageContext { HttpContext = b.Http.HttpContext! } }; Assert.IsType<ForbidResult>(await page.OnGetAsync("hr-manager", null, default));
    }
    [Fact]
    public async Task Other_uploaders_and_companies_cannot_read_confirm_or_cancel_a_preview()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var id = await Upload(b, Row(s)); var preview = await b.Service.PreviewAsync(id, default);
        foreach (var other in new[] { s with { Actor = s.OtherActor }, s with { Company = s.ForeignCompany } })
        {
            var hostile = Services(db, other); Assert.Empty(await hostile.Service.HistoryAsync(default)); await Assert.ThrowsAsync<EmployeeRuleException>(() => hostile.Service.PreviewAsync(id, default)); await Assert.ThrowsAsync<EmployeeRuleException>(() => hostile.Service.ConfirmAsync(id, Version(preview), true, default)); await Assert.ThrowsAsync<EmployeeRuleException>(() => hostile.Service.CancelAsync(id, Version(preview), default));
        }
        Assert.Equal("Preview", (await b.Service.PreviewAsync(id, default)).Batch.Status);
    }
    [Fact]
    public async Task Revoked_permission_inactive_account_and_admin_group_never_gain_access()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var id = await Upload(b, Row(s)); var preview = await b.Service.PreviewAsync(id, default); b.Nav.CanAddEmployees = false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.ConfirmAsync(id, Version(preview), true, default)); b.Nav.CanAddEmployees = true;
        await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, false)); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.PreviewAsync(id, default));
        await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(u => u.IsActive, true)); var row = Row(s); row[31] = "new@example.invalid"; row[32] = "SYSTEM_DEVELOPER";
        var blocked = await Upload(b, row); var result = await b.Service.PreviewAsync(blocked, default); Assert.False(result.CanConfirm); Assert.Contains(result.Rows[0].Errors, x => x.Contains("cannot grant"));
    }
    [Fact]
    public async Task Confirmation_requires_review_current_version_and_unexpired_preview_and_cancel_removes_payload()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var b = Services(db, s); var id = await Upload(b, Row(s)); var p = await b.Service.PreviewAsync(id, default);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(p), false, default)); await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, "stale", true, default));
        await b.Service.CancelAsync(id, Version(p), default); var cancelled = await b.Service.PreviewAsync(id, default); Assert.Equal("Cancelled", cancelled.Batch.Status); Assert.Null(cancelled.Batch.ProtectedPayload); await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(cancelled), true, default));
        var expiredId = await Upload(b, Row(s)); var old = await b.Service.PreviewAsync(expiredId, default);
        await db.Set<EmployeeImportBatch>().Where(x => x.Id == expiredId).ExecuteUpdateAsync(x => x.SetProperty(p => p.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(expiredId, Version(old), true, default)); var expired = await b.Service.PreviewAsync(expiredId, default); Assert.Equal("Expired", expired.Batch.Status); Assert.Null(expired.Batch.ProtectedPayload);
    }
    [Fact]
    public async Task A_late_row_failure_rolls_back_all_employee_salary_assignment_login_and_success_audit_rows()
    {
        await using var db = fixture.NewContext(); var s = await SeedAsync(db); var http = new Http { HttpContext = new DefaultHttpContext() }; var audit = new FailSecondEmployeeAudit(new HrmsAuditWriter(db, http)); var b = Services(db, s, overrideAudit: audit); http.HttpContext = b.Http.HttpContext;
        var course = new Course { CompanyId = s.Company, Title = "Rollback onboarding", Status = "Published", AutoEnroll = true, TargetAudienceType = "ALL", CreatedAt = DateTimeOffset.UtcNow };
        db.Courses.Add(course); await db.SaveChangesAsync();
        var before = await db.Employees.CountAsync(); var salaryBefore = await db.Set<EmployeeSalaryHistory>().CountAsync(); var id = await Upload(b, Row(s), Row(s, "B")); var p = await b.Service.PreviewAsync(id, default); Assert.True(p.CanConfirm);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => b.Service.ConfirmAsync(id, Version(p), true, default)); Assert.Equal(2, audit.EmployeeWrites); Assert.Equal(before, await db.Employees.CountAsync()); Assert.Equal(salaryBefore, await db.Set<EmployeeSalaryHistory>().CountAsync()); Assert.Empty(b.Sender.Messages);
        Assert.Empty(await db.CourseEnrollments.Where(x => x.CourseId == course.Id).ToListAsync());
        Assert.Empty(await db.AuditLogs.Where(x => x.CompanyId == s.Company && x.EntityType == "Employee").ToListAsync()); Assert.Equal("Preview", (await b.Service.PreviewAsync(id, default)).Batch.Status); Assert.Contains(await db.AuditLogs.Where(x => x.CompanyId == s.Company).ToListAsync(), x => x.ActionDescription!.Contains("rejected"));
    }
    private sealed class FailSecondEmployeeAudit(IHrmsAuditWriter writer) : IHrmsAuditWriter
    {
        public int EmployeeWrites { get; private set; }
        public void Record(string entity, AuditAction action, long id, string description, object metadata)
        { if (entity == "Employee" && ++EmployeeWrites == 2) throw new EmployeeRuleException("Simulated second-row failure."); writer.Record(entity, action, id, description, metadata); }
        public void RecordChanges(string entity, AuditAction action, long id, string description, string? section, IReadOnlyList<AuditChange> changes) => writer.RecordChanges(entity, action, id, description, section, changes);
    }
    [Fact]
    public async Task Concurrent_confirmation_has_one_committed_batch_and_identical_results_for_every_retry()
    {
        Seed s; Guid id; string version;
        await using (var db = fixture.NewContext()) { s = await SeedAsync(db); var b = Services(db, s); id = await Upload(b, Row(s), Row(s, "B")); version = Version(await b.Service.PreviewAsync(id, default)); }
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ => { await using var context = fixture.NewContext(); return await Services(context, s).Service.ConfirmAsync(id, version, true, default); }));
        Assert.All(outcomes, result => Assert.Equal(outcomes[0].Select(x => x.EmployeeId), result.Select(x => x.EmployeeId)));
        await using var check = fixture.NewContext(); Assert.Equal(3, await check.Employees.CountAsync(x => x.CompanyId == s.Company));
    }
}
