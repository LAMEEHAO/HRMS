using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class SystemThemePermissionTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Palette_save_requires_company_settings_edit_and_the_active_company()
    {
        var (companyId, otherCompanyId) = await AddCompaniesAsync();
        var userId = await fixture.AddUserAsync("palette-editor@example.invalid");
        var http = Request(userId, companyId);
        await using var db = fixture.NewScopedContext(companyId, http);
        var catalog = new RoleDashboardCatalog();
        var navigation = new SettingsNavigation(catalog);
        var audit = new HrmsAuditWriter(db, http);
        var themes = new SystemThemeService(db, audit);
        var page = new SystemParameterSetupModel(db, catalog, new RoleDashboardResolver(catalog), navigation,
            new SystemParameterService(db, new CurrentCompanyContext(http)), audit)
        {
            PageContext = new PageContext { HttpContext = http.HttpContext! }
        };
        var slug = catalog.FindByRoleCode("SUPER_ADMIN")!.Slug;

        Assert.IsType<ForbidResult>(await page.OnPostSavePaletteAsync(slug, companyId, "green", null, themes, default));
        navigation.CanEditCompanySettings = true;
        Assert.IsType<BadRequestObjectResult>(await page.OnPostSavePaletteAsync(slug, otherCompanyId, "green", null, themes, default));
        Assert.IsType<BadRequestObjectResult>(await page.OnPostSavePaletteAsync(slug, companyId, "custom", "bad", themes, default));
        page.ParameterScope = "global";
        Assert.IsType<ForbidResult>(await page.OnPostSavePaletteAsync(slug, companyId, "green", null, themes, default));
        page.ParameterScope = "company";

        Assert.IsType<JsonResult>(await page.OnPostSavePaletteAsync(slug, companyId, "green", null, themes, default));
        Assert.Equal("green", (await themes.GetCompanyThemeAsync(companyId)).Theme);
        Assert.Equal("blue", (await themes.GetCompanyThemeAsync(otherCompanyId)).Theme);
        Assert.Equal("blue", await themes.GetThemeAsync());
        var log = await db.AuditLogs.SingleAsync(a => a.EntityType == "SystemSetting");
        Assert.Equal(companyId, log.CompanyId);
        Assert.Contains("UI_THEME", log.MetadataJson);
    }

    [Fact]
    public async Task Palette_overrides_update_one_row_and_keep_the_global_fallback()
    {
        var (companyId, otherCompanyId) = await AddCompaniesAsync();
        await using var db = fixture.NewContext();
        db.SystemSettings.Add(new SystemSetting
        {
            SettingKey = "ui.theme",
            ValueJson = """{"theme":"brown"}""",
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var themes = new SystemThemeService(db);
        Assert.Equal("brown", (await themes.GetCompanyThemeAsync(companyId)).Theme);
        await themes.SetCompanyThemeAsync(companyId, "green", null, null);
        await themes.SetCompanyThemeAsync(companyId, "custom", "#EA378D", null);
        Assert.Equal(new SystemThemeState("custom", "#ea378d"), await themes.GetCompanyThemeAsync(companyId));
        Assert.Equal("brown", (await themes.GetCompanyThemeAsync(otherCompanyId)).Theme);
        Assert.True((await db.SystemSettings.SingleAsync(s => s.CompanyId == companyId && s.SettingKey == "ui.theme")).IsOverride);
    }

    private async Task<(long Company, long OtherCompany)> AddCompaniesAsync()
    {
        await using var db = fixture.NewContext();
        var first = new Company { CompanyCode = $"PAL-{Guid.NewGuid():N}"[..14], CompanyName = "Palette Company", IsActive = true };
        var other = new Company { CompanyCode = $"PAL-{Guid.NewGuid():N}"[..14], CompanyName = "Other Company", IsActive = true };
        db.Companies.AddRange(first, other);
        await db.SaveChangesAsync();
        return (first.Id, other.Id);
    }

    private static HttpContextAccessor Request(long userId, long companyId)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, "SUPER_ADMIN"),
                new Claim(CompanyClaims.CompanyId, companyId.ToString())
            ], "test"))
        };
        context.Request.Headers.Accept = "application/json";
        return new HttpContextAccessor { HttpContext = context };
    }

    private sealed class SettingsNavigation(RoleDashboardCatalog catalog) : INavigationPermissionService
    {
        public bool CanEditCompanySettings { get; set; }
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? roleCode) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult(catalog.FindByRoleCode("SUPER_ADMIN"));

        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken cancellationToken = default) =>
            Task.FromResult<ModuleAccess?>(slug is null ? null : new ModuleAccess(1, slug, slug, slug, "Settings", false,
                slug == "system-parameter-global" || CanEditCompanySettings, false, false, false, false));

        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }
}
