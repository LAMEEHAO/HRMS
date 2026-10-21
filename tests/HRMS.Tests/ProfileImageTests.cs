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
    public async Task Hourly_limit_is_per_individual_and_blocks_additional_upload_without_changing_picture()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company);
        for (var i = 0; i < 20; i++) db.Add(new ProfileImage { Id = Guid.NewGuid(), CompanyId = s.Company, EmployeeId = s.Employee, Kind = "EMPLOYEE", Content = [1], Width = 512, Height = 512, CreatedBy = s.Actor, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(); var version = await Version(db, s.Employee);
        await Assert.ThrowsAsync<PictureRuleException>(() => Service(db, actor).SaveAsync(actor, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        Assert.Equal(version, await Version(db, s.Employee));
        var other = Principal(s.Other, s.Company);
        await Service(db, other).SaveAsync(other, "employee", s.OtherEmployee, await Version(db, s.OtherEmployee), PictureFixture.File(), new(), default);
    }
    private static ClaimsPrincipal Principal(long user, long company) => new(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.ToString()), new(ClaimTypes.Role, "HR_MANAGER"), new(CompanyClaims.CompanyId, company.ToString())], "ImageFixture"));
    [Fact]
    public async Task View_only_profile_access_allows_only_own_photo_without_personal_data_edit_or_company_logo_edit()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var user = Principal(s.Actor, s.Company);
        var nav = new NotificationTests.TestNavigation { Edit = false, OnlyModule = "my-contact-information" }; var service = Service(db, user, nav);
        var before = await db.Employees.AsNoTracking().SingleAsync(x => x.Id == s.Employee);
        Assert.True(await ProfileImageService.MayEditOwnAsync(nav, user, default));
        var saved = await service.SaveAsync(user, "employee", s.Employee, await Version(db, s.Employee), PictureFixture.File(), new(), default);
        var after = await db.Employees.AsNoTracking().SingleAsync(x => x.Id == s.Employee);
        Assert.NotEqual(before.PhotoUrl, after.PhotoUrl); Assert.Equal(before.FullName, after.FullName); Assert.Equal(before.CompanyId, after.CompanyId); Assert.Equal(before.PositionId, after.PositionId);
        Assert.False((await nav.GetModuleAccessAsync(user, "my-contact-information"))!.CanEdit);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(user, "employee", s.OtherEmployee, saved.Version, PictureFixture.File(), new(), default));
        var companyVersion = await Version(db, s.Company, true);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(user, "company", s.Company, companyVersion, PictureFixture.File(), new(), default));
        nav.OnlyModule = "employee-list"; Assert.False(await ProfileImageService.MayEditOwnAsync(nav, user, default));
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
    public async Task Ownership_current_company_permissions_inactive_accounts_and_stale_versions_are_enforced()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var user = Principal(s.Actor, s.Company); var version = await Version(db, s.Employee);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user).SaveAsync(user, "employee", s.OtherEmployee, version, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, user, new() { Allowed = false }).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        var wrongCompany = Principal(s.Actor, s.ForeignCompany); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Service(db, wrongCompany).SaveAsync(wrongCompany, "employee", s.Employee, version, PictureFixture.File(), new(), default));
        await Assert.ThrowsAsync<PictureRuleException>(() => Service(db, user).SaveAsync(user, "employee", s.Employee, "invalid", PictureFixture.File(), new(), default));
        var saved = await Service(db, user).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default);
        await Assert.ThrowsAsync<PictureRuleException>(() => Service(db, user).SaveAsync(user, "employee", s.Employee, version, PictureFixture.File(), new(), default));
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
}
