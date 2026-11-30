using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class PasswordChangeServiceTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class RequestAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class MemoryTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    [Fact]
    public async Task PasswordChangeService_validates_policy_and_current_password_without_blocking_legacy_default_password()
    {
        await using var db = fixture.NewContext();
        var email = $"pwchg-{Guid.NewGuid():N}@example.invalid";
        var userId = await fixture.AddUserAsync(email);
        var currentPass = "Current-Pass!2026";
        var legacyDefaultPass = "Legacy-Default!2026";

        // Even if an old sensitive security.default_new_user_password row exists in dbo.system_settings,
        // PasswordChangeService must no longer block users from choosing that strong password.
        var existingLegacyRow = await db.SystemSettings.FirstOrDefaultAsync(s =>
            s.CompanyId == null && s.SettingKey == "security.default_new_user_password");
        var legacyHash = SqlServerFixture.Hasher.HashPassword(new UserAccount(), legacyDefaultPass);
        if (existingLegacyRow is null)
        {
            db.SystemSettings.Add(new SystemSetting
            {
                CompanyId = null,
                SettingKey = "security.default_new_user_password",
                ValueJson = $"{{\"passwordHash\":\"{legacyHash}\"}}",
                IsSensitive = true,
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existingLegacyRow.ValueJson = $"{{\"passwordHash\":\"{legacyHash}\"}}";
            existingLegacyRow.IsActive = true;
        }

        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.PasswordHash = SqlServerFixture.Hasher.HashPassword(user, currentPass);
        user.MustChangePassword = false;
        user.FailedLoginAttempts = 0;
        user.LockedAt = null;
        await db.SaveChangesAsync();

        var http = new RequestAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test"))
            }
        };
        var service = new PasswordChangeService(
            db,
            SqlServerFixture.Hasher,
            new HrmsAuditWriter(db, http),
            Options.Create(new AuthenticationOptions { MaximumFailedAttempts = 3 }));

        // Standard validations still apply
        Assert.Equal(PasswordChangeService.MismatchMessage, (await service.ChangeAsync(userId, currentPass, legacyDefaultPass, "Different!2026x", default)).Error);
        Assert.Equal(PasswordPolicy.Message, (await service.ChangeAsync(userId, currentPass, "weak", "weak", default)).Error);
        Assert.Equal(PasswordChangeService.SameAsCurrentMessage, (await service.ChangeAsync(userId, currentPass, currentPass, currentPass, default)).Error);
        Assert.Equal(PasswordChangeService.WrongCurrentMessage, (await service.ChangeAsync(userId, "Wrong!Pass12345", legacyDefaultPass, legacyDefaultPass, default)).Error);

        // Changing to the strong password (even though it matched the old DB default row) now succeeds cleanly
        var ok = await service.ChangeAsync(userId, currentPass, legacyDefaultPass, legacyDefaultPass, default);
        Assert.True(ok.Succeeded, ok.Error);

        var updated = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        Assert.Equal(0, updated.FailedLoginAttempts);
        Assert.False(updated.MustChangePassword);
        Assert.NotEqual(
            Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed,
            SqlServerFixture.Hasher.VerifyHashedPassword(updated, updated.PasswordHash, legacyDefaultPass));
    }

    private sealed class SuperAdminNavigation(IRoleDashboardCatalog catalog) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? roleCode) => roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN";
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
            => Task.FromResult(catalog.FindByRoleCode("SUPER_ADMIN"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? moduleSlug, CancellationToken cancellationToken = default)
            => Task.FromResult<ModuleAccess?>(new ModuleAccess(1, "SYSTEM_PARAMETER_SETUP", "System Parameter Setup", moduleSlug ?? "system-parameter-setup", "IT Setup", true, true, true, true, true, true, "ORGANIZATION"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    [Fact]
    public async Task Global_system_parameters_never_expose_removed_default_password_setting()
    {
        await using var db = fixture.NewContext();
        var code = "SP" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var company = new Company { CompanyCode = code, CompanyName = "Param Co", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(company);
        await db.SaveChangesAsync();

        var userId = await fixture.AddUserAsync($"{code.ToLowerInvariant()}@example.invalid");
        db.Add(new UserCompanyAccess { UserId = userId, CompanyId = company.Id, IsDefault = true });
        await db.SaveChangesAsync();

        var http = new RequestAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                    new Claim(ClaimTypes.Role, "SUPER_ADMIN"),
                    new Claim(CompanyClaims.CompanyId, company.Id.ToString())
                ], "test"))
            }
        };
        var current = new CurrentCompanyContext(http);
        var catalog = new RoleDashboardCatalog();
        var page = new SystemParameterSetupModel(
            db,
            catalog,
            new RoleDashboardResolver(catalog),
            new SuperAdminNavigation(catalog),
            new SystemParameterService(db, current),
            new HrmsAuditWriter(db, http))
        {
            ParameterScope = "global",
            PageContext = new PageContext { HttpContext = http.HttpContext! },
            TempData = new TempDataDictionary(http.HttpContext!, new MemoryTempData())
        };

        Assert.IsType<PageResult>(await page.OnGetAsync("super-admin", "edit-default-password", null, default));
        Assert.True(page.IsGlobalDefaults);
        Assert.Equal(string.Empty, page.SelectedMode);
        Assert.DoesNotContain(page.Parameters, p => p.Code == "DEFAULT_NEW_USER_PASSWORD");
    }
}
