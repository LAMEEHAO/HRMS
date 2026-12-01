using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class ProfileImageTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed = 910000;
    private sealed record Scenario(long Company, long ForeignCompany, long Actor, long Employee, long Other, long OtherEmployee, long ForeignEmployee);
    private static readonly IDataProtectionProvider Keys = new EphemeralDataProtectionProvider();
    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        var id = Interlocked.Add(ref seed, 20); var now = DateTimeOffset.UtcNow;
        db.Companies.AddRange(new Company { Id = id, CompanyCode = "P" + id, CompanyName = "Fictional image company", IsActive = true }, new Company { Id = id + 1, CompanyCode = "F" + id, CompanyName = "Foreign image company", IsActive = true });
        db.BranchSites.Add(new BranchSite { Id = id, CompanyId = id, SiteCode = "HQ", SiteName = "Fictional branch" });
        db.Departments.Add(new Department { Id = id, CompanyId = id, DepartmentCode = "IT", DepartmentName = "IT" });
        db.Positions.Add(new Position { Id = id, CompanyId = id, DepartmentId = id, JobGradeId = id, PositionCode = "DEV", PositionTitle = "Developer" });
        db.JobGrades.Add(new JobGrade { Id = id, GradeCode = "G" + id, GradeName = "Fictional grade" });
        for (var i = 2; i <= 4; i++) db.Employees.Add(new Employee { Id = id + i, CompanyId = i == 4 ? id + 1 : id, BranchId = id, DepartmentId = id, PositionId = id, JobGradeId = id,
            EmployeeNo = "QA" + (id + i), FullName = "Fictional employee " + i, IsActive = true, PhotoUrl = "https://example.invalid/old.png", CreatedAt = now });
        for (var i = 2; i <= 3; i++) db.Users.Add(new UserAccount { Id = id + i, EmployeeId = id + i, Email = "image" + (id + i) + "@example.invalid", PasswordHash = "unused", IsActive = true, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(); return new(id, id + 1, id + 2, id + 2, id + 3, id + 3, id + 4);
    }
    [Fact]
    public async Task First_picture_without_previous_URL_and_locked_or_unlinked_accounts_are_handled()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company);
        await db.Employees.Where(x => x.Id == s.Employee).ExecuteUpdateAsync(x => x.SetProperty(e => e.PhotoUrl, (string?)null));
        var saved = await Service(db, actor).SaveAsync(actor, "employee", s.Employee, await Version(db, s.Employee), PictureFixture.File(), new(), default);
        Assert.NotNull(await Service(db, actor).ReadAsync(actor, Guid.Parse(saved.Url[15..]), default));
        var version = saved.Version;
        await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(a => a.LockedAt, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, actor).SaveAsync(actor, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(a => a.LockedAt, (DateTimeOffset?)null).SetProperty(a => a.EmployeeId, (long?)null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, actor).SaveAsync(actor, "employee", s.Employee, version, PictureFixture.File(), new(), default));
    }
    [Fact]
    public async Task Unlimited_uploads_allow_hr_to_upload_beyond_twenty_photos_in_an_hour()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company);
        for (var i = 0; i < 25; i++) db.Add(new ProfileImage { Id = Guid.NewGuid(), CompanyId = s.Company, EmployeeId = s.Employee, Kind = "EMPLOYEE", Content = [1], Width = 512, Height = 512, CreatedBy = s.Actor, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var version = await Version(db, s.OtherEmployee);
        var saved = await Service(db, actor).SaveAsync(actor, "employee", s.OtherEmployee, version, PictureFixture.File(), new(), default);
        Assert.NotEqual(version, saved.Version);
        Assert.NotNull(await Service(db, actor).ReadAsync(actor, Guid.Parse(saved.Url[15..]), default));
    }
    private static ClaimsPrincipal Principal(long user, long company) => new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.ToString()), new(ClaimTypes.Role, "HR_MANAGER"), new(CompanyClaims.CompanyId, company.ToString())], "ImageFixture"));
    [Fact]
    public async Task Self_service_and_view_only_cannot_upload_photos_while_hr_edit_can_update_employee_photos()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var user = Principal(s.Actor, s.Company);
        var selfNav = new NotificationTests.TestNavigation { Edit = false, OnlyModule = "my-contact-information" };
        var selfService = Service(db, user, selfNav);
        Assert.True(await ProfileImageService.MayEditOwnAsync(selfNav, user, default));
        Assert.False(await ProfileImageService.MayManageEmployeePhotoAsync(selfNav, user, default));
        var ownVersion = await Version(db, s.Employee);
        var otherVersion = await Version(db, s.OtherEmployee);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => selfService.SaveAsync(user, "employee", s.Employee, ownVersion, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => selfService.SaveAsync(user, "employee", s.OtherEmployee, otherVersion, PictureFixture.File(), new(), default));
        var companyVersion = await Version(db, s.Company, true);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => selfService.SaveAsync(user, "company", s.Company, companyVersion, PictureFixture.File(), new(), default));

        var hrViewOnly = new NotificationTests.TestNavigation { Edit = false, OnlyModule = "employee-list" };
        Assert.False(await ProfileImageService.MayEditOwnAsync(hrViewOnly, user, default));
        Assert.False(await ProfileImageService.MayManageEmployeePhotoAsync(hrViewOnly, user, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user, hrViewOnly).SaveAsync(user, "employee", s.OtherEmployee, otherVersion, PictureFixture.File(), new(), default));

        var hrEdit = new NotificationTests.TestNavigation { Edit = true, OnlyModule = "employee-list" };
        Assert.True(await ProfileImageService.MayManageEmployeePhotoAsync(hrEdit, user, default));
        var before = await db.Employees.AsNoTracking().SingleAsync(x => x.Id == s.OtherEmployee);
        var saved = await Service(db, user, hrEdit).SaveAsync(user, "employee", s.OtherEmployee, otherVersion, PictureFixture.File(), new(), default);
        var after = await db.Employees.AsNoTracking().SingleAsync(x => x.Id == s.OtherEmployee);
        Assert.Equal(saved.Url, after.PhotoUrl);
        Assert.NotEqual(before.PhotoUrl, after.PhotoUrl); Assert.Equal(before.FullName, after.FullName); Assert.Equal(before.CompanyId, after.CompanyId); Assert.Equal(before.PositionId, after.PositionId);
        // Employee still sees their own HR-uploaded photo even with my-profile-only access.
        var recipient = Principal(s.Other, s.Company);
        Assert.NotNull(await Service(db, recipient, selfNav).ReadAsync(recipient, Guid.Parse(saved.Url[15..]), default));
    }
    private static ProfileImageService Service(HrmsDbContext db, ClaimsPrincipal principal, NotificationTests.TestNavigation? nav = null, IDataProtectionProvider? keys = null) =>
        new(db, nav ?? new(), new CompanyContextService(db), keys ?? Keys, new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = principal } });
    private static async Task<string> Version(HrmsDbContext db, long id, bool company = false) => Convert.ToBase64String(company
        ? await db.Companies.AsNoTracking().Where(x => x.Id == id).Select(x => x.RowVersion).SingleAsync()
        : await db.Employees.AsNoTracking().Where(x => x.Id == id).Select(x => x.RowVersion).SingleAsync());

    [Fact]
    public async Task Own_upload_is_encrypted_atomic_audited_and_uses_individual_identity_then_old_URL_is_revoked()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var user = Principal(s.Actor, s.Company); var service = Service(db, user);
        var first = await service.SaveAsync(user, "employee", s.Employee, await Version(db, s.Employee), PictureFixture.File(), new(), default);
        var bytes = await service.ReadAsync(user, Guid.Parse(first.Url[15..]), default); Assert.NotNull(bytes); Assert.Equal(137, bytes![0]);
        var stored = await db.Set<ProfileImage>().AsNoTracking().SingleAsync(x => x.EmployeeId == s.Employee); Assert.NotEqual(137, stored.Content[0]); Assert.Equal(s.Actor, stored.CreatedBy); Assert.Equal(s.Employee, stored.EmployeeId);
        var audit = await db.AuditLogs.AsNoTracking().SingleAsync(x => x.EntityId == s.Employee && x.EntityType == "Employee"); Assert.Equal(s.Actor, audit.UserId); Assert.Equal(s.Company, audit.CompanyId); Assert.Contains("PictureUpdated", audit.MetadataJson); Assert.DoesNotContain("base64", audit.MetadataJson);
        var second = await service.SaveAsync(user, "employee", s.Employee, first.Version, PictureFixture.File(), new(Zoom: 2), default);
        Assert.Null(await service.ReadAsync(user, stored.Id, default)); Assert.NotNull(await service.ReadAsync(user, Guid.Parse(second.Url[15..]), default));
        Assert.Equal(2, await db.Set<ProfileImage>().CountAsync(x => x.CompanyId == s.Company)); Assert.Equal(2, await db.AuditLogs.CountAsync(x => x.EntityId == s.Employee));
    }
    [Fact]
    public async Task Hr_scope_current_company_permissions_inactive_records_and_stale_versions_are_enforced()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var user = Principal(s.Actor, s.Company);
        var version = await Version(db, s.Employee);
        var foreignVersion = await Version(db, s.ForeignEmployee);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user).SaveAsync(user, "employee", s.ForeignEmployee, foreignVersion, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user, new() { Allowed = false }).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user, new() { Edit = false }).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user, new() { OnlyModule = "my-profile" }).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        var wrongCompany = Principal(s.Actor, s.ForeignCompany); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, wrongCompany).SaveAsync(wrongCompany, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<PictureRuleException>(() => Service(db, user).SaveAsync(user, "employee", s.Employee, "invalid", PictureFixture.File(), new(), default));
        var saved = await Service(db, user).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default);
        await Assert.ThrowsAsync<PictureRuleException>(() => Service(db, user).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        await db.Employees.Where(x => x.Id == s.OtherEmployee).ExecuteUpdateAsync(x => x.SetProperty(e => e.IsActive, false));
        var inactiveVersion = await Version(db, s.OtherEmployee);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user).SaveAsync(user, "employee", s.OtherEmployee, inactiveVersion, PictureFixture.File(), new(), default));
        await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(a => a.IsActive, false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user).ReadAsync(user, Guid.Parse(saved.Url[15..]), default));
        Assert.Equal(1, await db.Set<ProfileImage>().CountAsync(x => x.CompanyId == s.Company));
    }
    [Fact]
    public async Task Foreign_photo_reads_need_existing_directory_scope_and_company_membership()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var owner = Principal(s.Actor, s.Company); var other = Principal(s.Other, s.Company);
        var saved = await Service(db, owner).SaveAsync(owner, "employee", s.Employee, await Version(db, s.Employee), PictureFixture.File(), new(), default); var key = Guid.Parse(saved.Url[15..]);
        Assert.Null(await Service(db, other, new() { OnlyModule = "my-profile" }).ReadAsync(other, key, default));
        Assert.NotNull(await Service(db, other).ReadAsync(other, key, default));
        Assert.Null(await Service(db, Principal(s.Other, s.ForeignCompany)).ReadAsync(Principal(s.Other, s.ForeignCompany), key, default));
        Assert.Null(await Service(db, owner).ReadAsync(owner, Guid.NewGuid(), default));
    }
    [Fact]
    public async Task Company_logo_update_preserves_other_fields_and_is_readable_in_chooser_without_Company_edit_permission()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company); var service = Service(db, actor);
        var foreignVersion = await Version(db, s.ForeignCompany, true);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(actor, "company", s.ForeignCompany, foreignVersion, PictureFixture.File(), new(Fit: true), default));
        var saved = await service.SaveAsync(actor, "company", s.Company, await Version(db, s.Company, true), PictureFixture.File(), new(Fit: true, Wide: true), default);
        Assert.Equal("Fictional image company", await db.Companies.Where(x => x.Id == s.Company).Select(x => x.CompanyName).SingleAsync());
        Assert.Equal(saved.Url, (await new CompanyContextService(db).GetAllowedAsync(s.Actor)).Single().DisplayLogoUrl);
        var viewer = Principal(s.Other, s.Company); Assert.NotNull(await Service(db, viewer, new() { Allowed = false }).ReadAsync(viewer, Guid.Parse(saved.Url[15..]), default));
        await db.Companies.Where(x => x.Id == s.Company).ExecuteUpdateAsync(x => x.SetProperty(c => c.IsActive, false));
        Assert.NotNull(await Service(db, viewer, new() { Allowed = false }).ReadAsync(viewer, Guid.Parse(saved.Url[15..]), default));
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.EntityType == "Company" && x.CompanyId == s.Company));
    }
    [Fact]
    public async Task Failed_decode_and_database_audit_failure_leave_the_original_picture_unchanged()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company); var service = Service(db, actor); var version = await Version(db, s.Employee);
        await Assert.ThrowsAsync<PictureRuleException>(() => service.SaveAsync(actor, "employee", s.Employee, version, PictureFixture.File([1, 2, 3]), new(), default));
#pragma warning disable EF1002 // Numeric ID generated by this isolated test fixture, not user input.
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE dbo.audit_logs ADD CONSTRAINT CK_picture_test_failure CHECK (company_id <> {s.Company} OR action_description <> N'Profile picture updated.')");
#pragma warning restore EF1002
        try { await Assert.ThrowsAsync<DbUpdateException>(() => service.SaveAsync(actor, "employee", s.Employee, version, PictureFixture.File(), new(), default)); }
        finally { await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.audit_logs DROP CONSTRAINT CK_picture_test_failure"); }
        db.ChangeTracker.Clear(); Assert.Equal("https://example.invalid/old.png", await db.Employees.Where(x => x.Id == s.Employee).Select(x => x.PhotoUrl).SingleAsync()); Assert.Empty(await db.Set<ProfileImage>().Where(x => x.CompanyId == s.Company).ToListAsync());
    }
    [Fact]
    public async Task Employee_creation_with_profile_picture_stores_encrypted_image_readable_by_hr()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db);
        async Task<long> EnsureRefTypeAsync(string code, string name, long fallbackId)
        {
            var existing = await db.ReferenceTypes.SingleOrDefaultAsync(x => x.TypeCode == code);
            if (existing != null) return existing.Id;
            db.ReferenceTypes.Add(new ReferenceType { Id = fallbackId, TypeCode = code, Name = name, IsActive = true });
            await db.SaveChangesAsync();
            return fallbackId;
        }
        var rtStatusId = await EnsureRefTypeAsync("EMPLOYMENT_STATUS", "Status", s.Company + 100);
        var rtSalaryId = await EnsureRefTypeAsync("SALARY_TYPE", "Salary", s.Company + 101);
        var rtRelId = await EnsureRefTypeAsync("RELATIONSHIP", "Relationship", s.Company + 102);
        var rtEmpTypeId = await EnsureRefTypeAsync("EMPLOYMENT_TYPE", "Employment Type", s.Company + 103);
        var rvProb = new ReferenceValue { Id = s.Company + 100, ReferenceTypeId = rtStatusId, CompanyId = s.Company, ValueCode = "PROBATION", ValueName = "Probation", IsActive = true };
        var rvMonthly = new ReferenceValue { Id = s.Company + 101, ReferenceTypeId = rtSalaryId, CompanyId = s.Company, ValueCode = "MONTHLY", ValueName = "Monthly", IsActive = true };
        var rvRel = new ReferenceValue { Id = s.Company + 102, ReferenceTypeId = rtRelId, CompanyId = s.Company, ValueCode = "SPOUSE", ValueName = "Spouse", IsActive = true };
        var rvEmpType = new ReferenceValue { Id = s.Company + 103, ReferenceTypeId = rtEmpTypeId, CompanyId = s.Company, ValueCode = "FULL_TIME", ValueName = "Full Time", IsActive = true };
        db.AddRange(rvProb, rvMonthly, rvRel, rvEmpType);
        await db.SaveChangesAsync();
        await db.BranchSites.Where(x => x.Id == s.Company).ExecuteUpdateAsync(x => x.SetProperty(b => b.IsActive, true));
        await db.Departments.Where(x => x.Id == s.Company).ExecuteUpdateAsync(x => x.SetProperty(d => d.IsActive, true));
        await db.Positions.Where(x => x.Id == s.Company).ExecuteUpdateAsync(x => x.SetProperty(p => p.IsActive, true));
        await db.JobGrades.Where(x => x.Id == s.Company).ExecuteUpdateAsync(x => x.SetProperty(g => g.IsActive, true));
        db.CompanyJobGrades.Add(new CompanyJobGrade { CompanyId = s.Company, JobGradeId = s.Company, IsActive = true });
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.test_photo_emp_numbers','SO') IS NULL EXEC('CREATE SEQUENCE dbo.test_photo_emp_numbers AS bigint START WITH 1');
            IF OBJECT_ID('dbo.sp_next_hrms_business_number','P') IS NULL EXEC('CREATE PROCEDURE dbo.sp_next_hrms_business_number
                @counter_type varchar(50), @company_id bigint=NULL, @prefix varchar(30), @counter_year int=NULL,
                @position_abbreviation varchar(30)=NULL, @generated_number varchar(100) OUTPUT AS
                SET @generated_number=CONCAT(@prefix,''-TEST-'',NEXT VALUE FOR dbo.test_photo_emp_numbers)');
            """);

        var actor = Principal(s.Actor, s.Company);
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = actor } };
        var current = new CurrentCompanyContext(http);
        var nav = new NotificationTests.TestNavigation();
        var audit = new HrmsAuditWriter(db, http);
        var parameters = new SystemParameterService(db, current);
        var lifecycle = new EmployeeLifecycleService(db, audit, http, current, parameters);
        var protector = PersonalDataProtector.CreateForStandaloneVerifier(Keys, new FakeWebHostEnvironment());
        var grants = new UserGroupGrantService(db, nav, http);
        var creation = new EmployeeCreationService(db, lifecycle, audit, protector, parameters, SqlServerFixture.Hasher, grants);
        var processed = await PictureProcessor.ProcessAsync(PictureFixture.File(), new(), false, default);

        var created = await creation.CreateAsync(new EmployeeCreationInput
        {
            Employment = new NewEmployeeEmployment
            {
                FullName = "Photo New Hire",
                BranchId = s.Company,
                PositionId = s.Company,
                SuperiorId = s.Employee,
                EmploymentTypeId = rvEmpType.Id,
                StatusId = rvProb.Id,
                DateOfJoining = DateOnly.FromDateTime(DateTime.UtcNow),
                ProbationEndDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)),
                BasicSalary = 4500m
            },
            Personal = new NewEmployeePersonal { IdentityNumber = "900101-14-5555", DateOfBirth = new DateOnly(1990, 1, 1) },
            Contact = new NewEmployeeContact { MobileNumber = "0123456789", CurrentAddress = "1 Test Street" },
            Bank = new NewEmployeeBank { BankName = "Test Bank", AccountHolder = "Photo New Hire", AccountNumber = "1234567890" },
            EmergencyContacts = [new NewEmployeeEmergencyContact { ContactName = "Next Of Kin", RelationshipId = rvRel.Id, ContactNumber = "0129998888" }]
        }, default, new EmployeeCreationOptions(Source: "ADD_EMPLOYEE_PAGE", ProfilePicture: processed));

        var employee = await db.Employees.AsNoTracking().SingleAsync(x => x.Id == created.EmployeeId);
        Assert.NotNull(employee.PhotoUrl);
        Assert.True(ProfileImageService.IsManaged(employee.PhotoUrl));
        var key = Guid.Parse(employee.PhotoUrl![15..]);
        var stored = await db.Set<ProfileImage>().AsNoTracking().SingleAsync(x => x.Id == key);
        Assert.Equal(created.EmployeeId, stored.EmployeeId);
        Assert.Equal("EMPLOYEE", stored.Kind);
        Assert.NotEqual(137, stored.Content[0]); // encrypted at rest
        var readable = await Service(db, actor, nav).ReadAsync(actor, key, default);
        Assert.NotNull(readable);
        Assert.Equal(137, readable![0]); // PNG signature after decrypt
    }
    private sealed class FakeWebHostEnvironment : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string WebRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = ModuleAuditNavigationMigrationTests.Root();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
