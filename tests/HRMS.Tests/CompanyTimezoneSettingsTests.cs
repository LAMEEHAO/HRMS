using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class CompanyTimezoneSettingsTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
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

    private sealed class SuperAdminNavigation(RoleDashboardCatalog catalog) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => false;
        public IReadOnlyList<string> SystemRoleCodes => ["SYSTEM_DEVELOPER", "SUPER_ADMIN"];
        public bool IsSystemRoleCode(string? roleCode) => roleCode is "SYSTEM_DEVELOPER" or "SUPER_ADMIN";
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
            => Task.FromResult(catalog.FindByRoleCode("SUPER_ADMIN"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? moduleSlug, CancellationToken cancellationToken = default)
            => Task.FromResult<ModuleAccess?>(new ModuleAccess(
                1,
                moduleSlug == "company" ? "COMPANY_SETUP" : "SYSTEM_PARAMETER_SETUP",
                "Setup",
                moduleSlug ?? "system-parameter-setup",
                "IT Setup",
                true, true, true, true, true, true, "ORGANIZATION"));
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class ReadyCompanySchema : ICompanySchemaService
    {
        public Task EnsureReadyAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class TestTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) =>
            Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class HeaderAuth(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        RequestAccessor http)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(http.HttpContext!.User.Claims, Scheme.Name)),
                Scheme.Name)));
    }

    private static (RequestAccessor Http, CurrentCompanyContext Current) CreateContext(long userId, long companyId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore().AddDataAnnotations();
        var http = new RequestAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                RequestServices = services.BuildServiceProvider(),
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                    new Claim(ClaimTypes.Role, "SUPER_ADMIN"),
                    new Claim(CompanyClaims.CompanyId, companyId.ToString()),
                    new Claim(CompanyClaims.CompanyName, "Timezone Test Co")
                ], "test"))
            }
        };
        return (http, new CurrentCompanyContext(http));
    }

    private static CompanyModel CreateCompanyPage(HrmsDbContext db, RequestAccessor http, CurrentCompanyContext current)
    {
        var catalog = new RoleDashboardCatalog();
        var audit = new HrmsAuditWriter(db, http);
        return new CompanyModel(
            db,
            catalog,
            new RoleDashboardResolver(catalog),
            new SuperAdminNavigation(catalog),
            new CompanyContextService(db),
            new ReadyCompanySchema(),
            new SystemParameterService(db, current),
            new HrSetupWriteService(db, audit, current))
        {
            PageContext = new PageContext { HttpContext = http.HttpContext! },
            TempData = new TempDataDictionary(http.HttpContext!, new MemoryTempData())
        };
    }

    private static SystemParameterSetupModel CreateParameterPage(
        HrmsDbContext db,
        RequestAccessor http,
        CurrentCompanyContext current,
        string scope = "company")
    {
        var catalog = new RoleDashboardCatalog();
        return new SystemParameterSetupModel(
            db,
            catalog,
            new RoleDashboardResolver(catalog),
            new SuperAdminNavigation(catalog),
            new SystemParameterService(db, current),
            new HrmsAuditWriter(db, http))
        {
            ParameterScope = scope,
            PageContext = new PageContext { HttpContext = http.HttpContext! },
            TempData = new TempDataDictionary(http.HttpContext!, new MemoryTempData())
        };
    }

    private async Task<(Company Company, long UserId)> SeedCompanyAndUserAsync(
        HrmsDbContext db,
        string timezone = CompanyTimeService.DefaultTimeZoneId)
    {
        var code = "TZ" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var now = DateTimeOffset.UtcNow;
        var company = new Company
        {
            CompanyCode = code,
            CompanyName = "Timezone Co " + code,
            RegistrationNumber = "REG-" + code,
            CompanyType = "Sdn Bhd",
            Address = "1 Jalan Test",
            Country = "Malaysia",
            State = "Selangor",
            Phone = "+60312345678",
            Email = $"{code.ToLowerInvariant()}@example.invalid",
            Timezone = timezone,
            IsActive = true,
            CreatedAt = now
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync();

        var userId = await fixture.AddUserAsync($"{code.ToLowerInvariant()}@example.invalid");
        db.UserCompanyAccesses.Add(new UserCompanyAccess
        {
            UserId = userId,
            CompanyId = company.Id,
            IsDefault = true
        });
        await db.SaveChangesAsync();
        return (company, userId);
    }

    [Fact]
    public void CompanyTimeService_validates_timezones_and_builds_selectable_options()
    {
        Assert.True(CompanyTimeService.IsValidTimeZoneId("Asia/Kuala_Lumpur"));
        Assert.True(CompanyTimeService.IsValidTimeZoneId("Asia/Tokyo"));
        Assert.True(CompanyTimeService.IsValidTimeZoneId("UTC"));
        Assert.True(CompanyTimeService.IsValidTimeZoneId("America/New_York"));

        Assert.False(CompanyTimeService.IsValidTimeZoneId("Asia/Kuala Lumpur"));
        Assert.False(CompanyTimeService.IsValidTimeZoneId("Invalid/Zone"));
        Assert.False(CompanyTimeService.IsValidTimeZoneId(""));
        Assert.False(CompanyTimeService.IsValidTimeZoneId(null));
        Assert.False(CompanyTimeService.IsValidTimeZoneId(new string('A', 101)));

        Assert.Equal("Asia/Kuala_Lumpur", CompanyTimeService.NormalizeTimeZoneId("  asia/kuala_lumpur "));
        Assert.Contains("Asia/Kuala_Lumpur", CompanyTimeService.FormatDisplayLabel("Asia/Kuala_Lumpur"));

        var withCustom = CompanyTimeService.GetSelectableOptions("Etc/GMT+12");
        Assert.Contains(withCustom, o => o.Id == "Etc/GMT+12");
        Assert.Contains(withCustom, o => o.Id == "Asia/Kuala_Lumpur");

        var withInvalid = CompanyTimeService.GetSelectableOptions("Invalid/Zone");
        Assert.DoesNotContain(withInvalid, o => o.Id == "Invalid/Zone");
    }

    [Fact]
    public async Task Company_edit_syncs_timezone_to_existing_parameter_writes_audit_and_rejects_invalid()
    {
        await using var db = fixture.NewContext();
        var (company, userId) = await SeedCompanyAndUserAsync(db);
        var (http, current) = CreateContext(userId, company.Id);

        // Seed parameter.timezone first so edit verifies bidirectional sync to existing SystemSetting.
        var paramService = new SystemParameterService(db, current);
        await paramService.EnsureReadyForScopeAsync(company.Id);

        // Invalid timezone fails closed and leaves DB untouched.
        var invalidPage = CreateCompanyPage(db, http, current);
        var trackedBeforeInvalid = await db.Companies.AsNoTracking().SingleAsync(c => c.Id == company.Id);
        invalidPage.Input = CompanyModel.CompanyInput.From(trackedBeforeInvalid);
        invalidPage.Input.Timezone = "Invalid/Zone";
        var invalidResult = await invalidPage.OnPostSaveAsync("super-admin", default);
        Assert.IsType<PageResult>(invalidResult);
        Assert.True(invalidPage.ModelState.ContainsKey("Input.Timezone"));
        Assert.Equal(
            CompanyTimeService.DefaultTimeZoneId,
            await db.Companies.AsNoTracking().Where(c => c.Id == company.Id).Select(c => c.Timezone).SingleAsync());

        // Valid timezone updates Company, audits change, and updates existing SystemSetting row.
        db.ChangeTracker.Clear();
        var validPage = CreateCompanyPage(db, http, current);
        var freshCompany = await db.Companies.AsNoTracking().SingleAsync(c => c.Id == company.Id);
        validPage.Input = CompanyModel.CompanyInput.From(freshCompany);
        validPage.Input.Timezone = "Asia/Tokyo";
        var saveResult = await validPage.OnPostSaveAsync("super-admin", default);
        Assert.IsType<RedirectToPageResult>(saveResult);
        Assert.Null(validPage.ErrorMessage);

        var updatedCompany = await db.Companies.AsNoTracking().SingleAsync(c => c.Id == company.Id);
        Assert.Equal("Asia/Tokyo", updatedCompany.Timezone);

        var logs = await db.AuditLogs.AsNoTracking()
            .Where(a => a.EntityType == "Company" && a.EntityId == company.Id)
            .ToListAsync();
        Assert.Contains(logs, a => a.MetadataJson != null && a.MetadataJson.Contains("Timezone") && a.MetadataJson.Contains("Asia/Tokyo"));

        var syncedParam = (await new SystemParameterService(db, current).GetSafeParametersForScopeAsync(company.Id))
            .Single(p => p.Code == SystemParameterService.TimeZoneCode);
        Assert.Equal("Asia/Tokyo", syncedParam.Value);
        Assert.True(syncedParam.IsCompanyOverride);

        // Adding a new company saves Company.Timezone without creating override SystemSetting rows upfront.
        db.ChangeTracker.Clear();
        var addPage = CreateCompanyPage(db, http, current);
        var newCode = "NW" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        addPage.Input = new CompanyModel.CompanyInput
        {
            CompanyCode = newCode,
            CompanyName = "New TZ Co",
            RegistrationNumber = "REG-" + newCode,
            CompanyType = "Sdn Bhd",
            Address = "2 Jalan Test",
            Country = "Malaysia",
            State = "KL",
            Timezone = "America/New_York",
            Phone = "+60311112222",
            Email = $"{newCode.ToLowerInvariant()}@example.invalid",
            IsActive = true
        };
        Assert.IsType<RedirectToPageResult>(await addPage.OnPostSaveAsync("super-admin", default));
        var created = await db.Companies.AsNoTracking().SingleAsync(c => c.CompanyCode == newCode);
        Assert.Equal("America/New_York", created.Timezone);
        Assert.False(await db.SystemSettings.AnyAsync(s => s.CompanyId == created.Id && s.IsOverride));

        // Reading safe parameters for the new company seeds/displays its chosen timezone.
        var createdParams = await new SystemParameterService(db, current).GetSafeParametersForScopeAsync(created.Id);
        var createdTzParam = createdParams.Single(p => p.Code == SystemParameterService.TimeZoneCode);
        Assert.Equal("America/New_York", createdTzParam.Value);
        Assert.True(createdTzParam.IsCompanyOverride);
    }

    [Fact]
    public async Task System_parameter_timezone_syncs_company_resets_to_global_and_propagates_safely()
    {
        await using var db = fixture.NewContext();
        var (companyInheriting, userId) = await SeedCompanyAndUserAsync(db, CompanyTimeService.DefaultTimeZoneId);
        var (companyOverridden, _) = await SeedCompanyAndUserAsync(db, "Europe/London");
        var (http, current) = CreateContext(userId, companyInheriting.Id);

        var paramService = new SystemParameterService(db, current);
        await paramService.EnsureReadyForScopeAsync(null);
        await paramService.EnsureReadyForScopeAsync(companyInheriting.Id);
        await paramService.EnsureReadyForScopeAsync(companyOverridden.Id);

        // Save TIMEZONE in Company scope -> updates both SystemSetting override and Company.Timezone.
        var companyParams = await paramService.GetSafeParametersForScopeAsync(companyInheriting.Id);
        var tzParam = companyParams.Single(p => p.Code == SystemParameterService.TimeZoneCode);

        var companyPage = CreateParameterPage(db, http, current, "company");
        companyPage.Input = new SystemParameterSetupModel.ParameterInput
        {
            Id = tzParam.Id,
            RowVersion = Convert.ToBase64String(tzParam.RowVersion),
            Value = "Invalid/Zone"
        };
        var invalidPost = await companyPage.OnPostSaveAsync("super-admin", default);
        Assert.IsType<PageResult>(invalidPost);
        Assert.True(companyPage.ModelState.ContainsKey("Input.Value"));

        db.ChangeTracker.Clear();
        companyPage = CreateParameterPage(db, http, current, "company");
        companyPage.Input = new SystemParameterSetupModel.ParameterInput
        {
            Id = tzParam.Id,
            RowVersion = Convert.ToBase64String(tzParam.RowVersion),
            Value = "Asia/Tokyo"
        };
        Assert.IsType<RedirectToPageResult>(await companyPage.OnPostSaveAsync("super-admin", default));

        var savedCompanySetting = await db.SystemSettings.AsNoTracking().SingleAsync(s => s.Id == tzParam.Id);
        Assert.True(savedCompanySetting.IsOverride);
        Assert.Equal("Asia/Tokyo", await db.Companies.AsNoTracking().Where(c => c.Id == companyInheriting.Id).Select(c => c.Timezone).SingleAsync());

        // Reset to Global -> sets IsOverride = false and reverts Company.Timezone to global default.
        db.ChangeTracker.Clear();
        var resetPage = CreateParameterPage(db, http, current, "company");
        Assert.IsType<RedirectToPageResult>(await resetPage.OnPostResetToGlobalAsync(
            "super-admin",
            savedCompanySetting.Id,
            Convert.ToBase64String(savedCompanySetting.RowVersion),
            default));

        var resetSetting = await db.SystemSettings.AsNoTracking().SingleAsync(s => s.Id == savedCompanySetting.Id);
        Assert.False(resetSetting.IsOverride);
        Assert.Equal(
            CompanyTimeService.DefaultTimeZoneId,
            await db.Companies.AsNoTracking().Where(c => c.Id == companyInheriting.Id).Select(c => c.Timezone).SingleAsync());

        // Global scope update propagates to inheriting companies without overwriting explicit overrides.
        var globalTzParam = (await new SystemParameterService(db, current).GetSafeParametersForScopeAsync(null))
            .Single(p => p.Code == SystemParameterService.TimeZoneCode);
        try
        {
            db.ChangeTracker.Clear();
            var globalPage = CreateParameterPage(db, http, current, "global");
            globalPage.Input = new SystemParameterSetupModel.ParameterInput
            {
                Id = globalTzParam.Id,
                RowVersion = Convert.ToBase64String(globalTzParam.RowVersion),
                Value = "Asia/Singapore"
            };
            Assert.IsType<RedirectToPageResult>(await globalPage.OnPostSaveAsync("super-admin", default));

            Assert.Equal(
                "Asia/Singapore",
                await db.Companies.AsNoTracking().Where(c => c.Id == companyInheriting.Id).Select(c => c.Timezone).SingleAsync());
            Assert.Equal(
                "Europe/London",
                await db.Companies.AsNoTracking().Where(c => c.Id == companyOverridden.Id).Select(c => c.Timezone).SingleAsync());
        }
        finally
        {
            // Restore Global TIMEZONE default so sibling tests see the standard default.
            var restoredGlobal = (await new SystemParameterService(db, current).GetSafeParametersForScopeAsync(null))
                .Single(p => p.Code == SystemParameterService.TimeZoneCode);
            if (restoredGlobal.Value != CompanyTimeService.DefaultTimeZoneId)
            {
                db.ChangeTracker.Clear();
                var restorePage = CreateParameterPage(db, http, current, "global");
                restorePage.Input = new SystemParameterSetupModel.ParameterInput
                {
                    Id = restoredGlobal.Id,
                    RowVersion = Convert.ToBase64String(restoredGlobal.RowVersion),
                    Value = CompanyTimeService.DefaultTimeZoneId
                };
                await restorePage.OnPostSaveAsync("super-admin", default);
            }
        }
    }

    [Fact]
    public async Task Runtime_formatting_uses_active_company_timezone()
    {
        await using var db = fixture.NewContext();
        var (coUtc, userId) = await SeedCompanyAndUserAsync(db, "UTC");
        var (coKl, _) = await SeedCompanyAndUserAsync(db, "Asia/Kuala_Lumpur");
        var (coTokyo, _) = await SeedCompanyAndUserAsync(db, "Asia/Tokyo");

        var utcInstant = new DateTimeOffset(2026, 6, 15, 22, 30, 0, TimeSpan.Zero);

        var (_, ctxUtc) = CreateContext(userId, coUtc.Id);
        var (_, ctxKl) = CreateContext(userId, coKl.Id);
        var (_, ctxTokyo) = CreateContext(userId, coTokyo.Id);

        var runtimeUtc = await new SystemParameterService(db, ctxUtc).GetRuntimeValuesAsync();
        var runtimeKl = await new SystemParameterService(db, ctxKl).GetRuntimeValuesAsync();
        var runtimeTokyo = await new SystemParameterService(db, ctxTokyo).GetRuntimeValuesAsync();

        Assert.Equal("UTC", runtimeUtc.TimeZone);
        Assert.Equal("Asia/Kuala_Lumpur", runtimeKl.TimeZone);
        Assert.Equal("Asia/Tokyo", runtimeTokyo.TimeZone);

        // 22:30 UTC on 15 Jun == 10:30 PM on 15 Jun (UTC), 06:30 AM on 16 Jun (MYT +8), 07:30 AM on 16 Jun (JST +9)
        Assert.Equal("15 Jun 2026, 10:30 PM", runtimeUtc.FormatDateTime(utcInstant));
        Assert.Equal("16 Jun 2026, 6:30 AM", runtimeKl.FormatDateTime(utcInstant));
        Assert.Equal("16 Jun 2026, 7:30 AM", runtimeTokyo.FormatDateTime(utcInstant));
    }

    [Fact]
    public async Task Real_Razor_pages_render_and_save_timezone_selectors()
    {
        await using var db = fixture.NewContext();
        var (company, userId) = await SeedCompanyAndUserAsync(db, CompanyTimeService.DefaultTimeZoneId);
        var (http, _) = CreateContext(userId, company.Id);

        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(CompanyModel).Assembly.GetName().Name,
            ContentRootPath = root,
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var catalog = new TranslationCatalog(Path.Combine(root, "Resources", "i18n"));
        Loc.Initialize(catalog);
        builder.Services.AddSingleton(catalog);
        builder.Services.AddSingleton<IStringLocalizerFactory, JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));
        builder.Services.AddTransient<IStringLocalizer>(sp =>
            sp.GetRequiredService<IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<UserLanguagePreferenceService>();

        builder.Services.AddSingleton(http);
        builder.Services.AddAuthentication("TzFixture").AddScheme<AuthenticationSchemeOptions, HeaderAuth>("TzFixture", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(CompanyModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext());
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>();
        builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>();
        builder.Services.AddSingleton<INavigationPermissionService>(sp =>
            new SuperAdminNavigation((RoleDashboardCatalog)sp.GetRequiredService<IRoleDashboardCatalog>()));
        builder.Services.AddSingleton<ISystemThemeService, TestTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext>(_ => new CurrentCompanyContext(http));
        builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>();
        builder.Services.AddScoped<AppearanceService>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>();
        builder.Services.AddScoped<IHrmsAuditWriter>(sp => new HrmsAuditWriter(sp.GetRequiredService<HrmsDbContext>(), http));
        builder.Services.AddScoped<HrSetupWriteService>();
        builder.Services.AddScoped<ICompanySchemaService, ReadyCompanySchema>();

        await using var host = builder.Build();
        host.UseDeveloperExceptionPage();
        host.UseRouting();
        host.UseAuthentication();
        host.UseAuthorization();
        host.MapRazorPages();
        await host.StartAsync();

        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = new Uri(host.Urls.Single())
            };

            // 1. Company Add & Edit pages render the Time Zone selector dropdown.
            var addHtml = await client.GetStringAsync("/Dashboard/super-admin/module/company?mode=add");
            Assert.Contains("name=\"Input.Timezone\"", addHtml);
            Assert.Contains("value=\"Asia/Kuala_Lumpur\"", addHtml);
            Assert.Contains("value=\"Asia/Tokyo\"", addHtml);

            var editHtml = await client.GetStringAsync($"/Dashboard/super-admin/module/company?mode=edit&id={company.Id}");
            Assert.Contains("name=\"Input.Timezone\"", editHtml);
            var companyToken = WebUtility.HtmlDecode(Regex.Match(editHtml, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            var companyRowVersion = WebUtility.HtmlDecode(Regex.Match(editHtml, "name=\"Input\\.RowVersion\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(companyToken);
            Assert.NotEmpty(companyRowVersion);

            // 2. Submitting Company Edit updates Timezone and reflects on Company Details & System Parameter Setup.
            var editForm = new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = companyToken,
                ["Input.Id"] = company.Id.ToString(),
                ["Input.RowVersion"] = companyRowVersion,
                ["Input.CompanyCode"] = company.CompanyCode,
                ["Input.CompanyName"] = company.CompanyName,
                ["Input.RegistrationNumber"] = company.RegistrationNumber!,
                ["Input.CompanyType"] = company.CompanyType!,
                ["Input.Address"] = company.Address!,
                ["Input.Country"] = company.Country!,
                ["Input.State"] = company.State!,
                ["Input.Timezone"] = "Asia/Tokyo",
                ["Input.Phone"] = company.Phone!,
                ["Input.Email"] = company.Email!,
                ["Input.IsActive"] = "true"
            };
            var companySaveResp = await client.PostAsync("/Dashboard/super-admin/module/company?handler=Save", new FormUrlEncodedContent(editForm));
            Assert.True(companySaveResp.StatusCode == HttpStatusCode.Redirect, await companySaveResp.Content.ReadAsStringAsync());
            Assert.Equal(
                "Asia/Tokyo",
                await db.Companies.AsNoTracking().Where(c => c.Id == company.Id).Select(c => c.Timezone).SingleAsync());

            var detailsHtml = WebUtility.HtmlDecode(await client.GetStringAsync($"/Dashboard/super-admin/module/company?mode=details&id={company.Id}"));
            Assert.Contains("Asia/Tokyo — Tokyo, Japan", detailsHtml);

            // 3. Company System Parameters lists TIMEZONE and renders Time Zone dropdown in edit mode.
            var paramsHtml = WebUtility.HtmlDecode(await client.GetStringAsync("/Dashboard/super-admin/module/system-parameter-setup?ParameterScope=company"));
            Assert.Contains("<code>TIMEZONE</code>", paramsHtml);
            Assert.Contains("Asia/Tokyo — Tokyo, Japan", paramsHtml);

            var tzSettingId = await db.SystemSettings.AsNoTracking()
                .Where(s => s.CompanyId == company.Id && s.SettingKey == SystemParameterService.TimeZoneSettingKey && s.DeletedAt == null)
                .Select(s => s.Id)
                .SingleAsync();

            var editParamHtml = await client.GetStringAsync($"/Dashboard/super-admin/module/system-parameter-setup?ParameterScope=company&mode=edit&id={tzSettingId}");
            Assert.Contains("<select", editParamHtml);
            Assert.Contains("value=\"Europe/London\"", editParamHtml);
            var paramToken = WebUtility.HtmlDecode(Regex.Match(editParamHtml, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            var paramRowVersion = WebUtility.HtmlDecode(Regex.Match(editParamHtml, "name=\"Input\\.RowVersion\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(paramToken);
            Assert.NotEmpty(paramRowVersion);

            // 4. Saving TIMEZONE via System Parameters updates dbo.companies.timezone cleanly.
            var paramSaveResp = await client.PostAsync(
                "/Dashboard/super-admin/module/system-parameter-setup?ParameterScope=company&handler=Save",
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = paramToken,
                    ["Input.Id"] = tzSettingId.ToString(),
                    ["Input.RowVersion"] = paramRowVersion,
                    ["Input.Value"] = "Europe/London"
                }));
            Assert.True(paramSaveResp.StatusCode == HttpStatusCode.Redirect, await paramSaveResp.Content.ReadAsStringAsync());

            Assert.Equal(
                "Europe/London",
                await db.Companies.AsNoTracking().Where(c => c.Id == company.Id).Select(c => c.Timezone).SingleAsync());
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
