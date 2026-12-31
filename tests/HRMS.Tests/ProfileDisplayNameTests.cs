using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class ProfileDisplayNameValidationTests
{
    [Theory]
    [InlineData("  Jane   O’Connor ", "Jane O’Connor")]
    [InlineData("王小明", "王小明")]
    [InlineData("Ame\u0301lie", "Amélie")]
    [InlineData("Lee_7 (HQ)", "Lee_7 (HQ)")]
    [InlineData("", null)] [InlineData("   ", null)] [InlineData(null, null)]
    public void Normalizes_display_names_and_allows_reset(string? input, string? expected) => Assert.Equal(expected, ProfileDisplayNameService.Validate(input));
    [Theory]
    [InlineData("<script>")] [InlineData("A\nB")] [InlineData("A\tB")] [InlineData("A\u202eB")] [InlineData("A\u200bB")] [InlineData("x")] [InlineData("---")]
    public void Rejects_markup_control_bidi_and_invalid_names(string input) => Assert.Throws<ProfileNameRuleException>(() => ProfileDisplayNameService.Validate(input));
    [Fact]
    public void Bounds_length() => Assert.Throws<ProfileNameRuleException>(() => ProfileDisplayNameService.Validate(new string('x', 61)));
}

public sealed partial class ProfileImageTests
{
    private static ProfileDisplayNameService Names(HrmsLogin.Data.HrmsDbContext db, System.Security.Claims.ClaimsPrincipal user, NotificationTests.TestNavigation? nav = null) =>
        new(db, nav ?? new(), new CompanyContextService(db), new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = user } });
    [Fact]
    public async Task Display_name_is_self_only_presentation_data_with_atomic_individual_audit_and_stale_edit_detection()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company); var names = Names(db, actor, new() { Edit = false, OnlyModule = "my-contact-information" });
        var before = await db.Users.AsNoTracking().SingleAsync(x => x.Id == s.Actor); var employee = await db.Employees.AsNoTracking().SingleAsync(x => x.Id == s.Employee);
        await names.SaveAsync(actor, "  Friendly   Name ", null, default);
        var after = await db.Users.AsNoTracking().SingleAsync(x => x.Id == s.Actor);
        Assert.Equal("Friendly Name", after.DisplayName); Assert.Equal(before.Email, after.Email); Assert.Equal(before.PasswordHash, after.PasswordHash); Assert.Equal(before.EmployeeId, after.EmployeeId); Assert.Equal(before.IsActive, after.IsActive);
        Assert.Equal(employee.FullName, await db.Employees.Where(x => x.Id == s.Employee).Select(x => x.FullName).SingleAsync()); Assert.Null(await db.Users.Where(x => x.Id == s.Other).Select(x => x.DisplayName).SingleAsync());
        var audit = await db.AuditLogs.SingleAsync(x => x.EntityType == "UserAccount" && x.EntityId == s.Actor); Assert.Equal(s.Actor, audit.UserId); Assert.Equal(s.Company, audit.CompanyId); Assert.Contains("DisplayNameUpdated", audit.MetadataJson); Assert.Contains("Friendly Name", audit.MetadataJson); Assert.DoesNotContain(before.PasswordHash, audit.MetadataJson);
        var displayed = AuditTrailDisplay.Render(audit, TimeZoneInfo.Utc, "Fictional actor", true); Assert.Contains(displayed.Changes, x => x.Field == "Display name" && x.After == "Friendly Name");
        await Assert.ThrowsAsync<ProfileNameRuleException>(() => names.SaveAsync(actor, "Other Name", null, default));
        await names.SaveAsync(actor, "Friendly Name", "Friendly Name", default); Assert.Single(await db.AuditLogs.Where(x => x.EntityType == "UserAccount" && x.EntityId == s.Actor).ToListAsync());
        await names.SaveAsync(actor, "", "Friendly Name", default); Assert.Null(await db.Users.Where(x => x.Id == s.Actor).Select(x => x.DisplayName).SingleAsync());
    }
    [Fact]
    public async Task Display_name_rejects_absent_profile_access_foreign_company_locked_unlinked_inactive_and_deleted_accounts()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Names(db, actor, new() { Allowed = false }).SaveAsync(actor, "Valid Name", null, default));
        var foreign = Principal(s.Actor, s.ForeignCompany); await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Names(db, foreign).SaveAsync(foreign, "Valid Name", null, default));
        await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(u => u.LockedAt, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Names(db, actor).SaveAsync(actor, "Valid Name", null, default));
        db.ChangeTracker.Clear(); await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(u => u.LockedAt, (DateTimeOffset?)null).SetProperty(u => u.EmployeeId, (long?)null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Names(db, actor).SaveAsync(actor, "Valid Name", null, default));
        db.ChangeTracker.Clear(); await db.Users.Where(x => x.Id == s.Actor).ExecuteUpdateAsync(x => x.SetProperty(u => u.EmployeeId, (long?)s.Employee).SetProperty(u => u.IsActive, false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Names(db, actor).SaveAsync(actor, "Valid Name", null, default));
        Assert.Empty(await db.AuditLogs.Where(x => x.CompanyId == s.Company).ToListAsync());
    }
    [Fact]
    public async Task Display_name_audit_failure_rolls_back_the_name_and_updates()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var actor = Principal(s.Actor, s.Company);
#pragma warning disable EF1002
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE dbo.audit_logs ADD CONSTRAINT CK_name_test_failure CHECK (company_id <> {s.Company} OR action_description <> N'Own display name updated.')");
#pragma warning restore EF1002
        try { await Assert.ThrowsAsync<DbUpdateException>(() => Names(db, actor).SaveAsync(actor, "Friendly Name", null, default)); }
        finally { await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.audit_logs DROP CONSTRAINT CK_name_test_failure"); }
        db.ChangeTracker.Clear(); Assert.Null(await db.Users.Where(x => x.Id == s.Actor).Select(x => x.DisplayName).SingleAsync());
    }
}
