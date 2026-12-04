using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using HrmsLogin.Models;
using HrmsLogin.Pages;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class CompanyChoiceLogoIntegrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed record TestUser(ClaimsPrincipal Principal);
    private sealed class Authentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, TestUser user)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(Request.Headers.ContainsKey("X-Anonymous") ? AuthenticateResult.NoResult()
            : AuthenticateResult.Success(new AuthenticationTicket(user.Principal, Scheme.Name)));
    }
    private sealed class Theme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }
    [Fact]
    public async Task Chooser_loads_each_authorized_company_logo_without_changing_membership_default_or_switch_controls()
    {
        await using var db = fixture.NewContext(); var now = DateTimeOffset.UtcNow;
        db.Companies.AddRange(new Company { Id = 101, CompanyCode = "HQ", CompanyName = "HQ Holdings Sdn Bhd", IsActive = true, LogoUrl = "https://example.invalid/hq.png" },
            new Company { Id = 102, CompanyCode = "OI", CompanyName = "Other company", IsActive = true, LogoUrl = "/uploads/company-logos/other.svg" },
            new Company { Id = 103, CompanyCode = "NO", CompanyName = "Not permitted", IsActive = true, LogoUrl = "https://example.invalid/NEVER_EXPOSE.png" },
            new Company { Id = 104, CompanyCode = "OLD", CompanyName = "Expired grant", IsActive = true, LogoUrl = "https://example.invalid/EXPIRED.png" });
        db.Employees.Add(new Employee { Id = 201, CompanyId = 101, FullName = "Fictional employee", IsActive = true });
        db.Users.Add(new UserAccount { Id = 301, EmployeeId = 201, Email = "company-choice@example.invalid", PasswordHash = "not used", IsActive = true, CreatedAt = now, UpdatedAt = now });
        db.UserCompanyAccesses.AddRange(new UserCompanyAccess { UserId = 301, CompanyId = 102 }, new UserCompanyAccess { UserId = 301, CompanyId = 104, ValidUntil = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3) });
        await db.SaveChangesAsync();
        var choices = await new CompanyContextService(db).GetAllowedAsync(301);
        Assert.Equal(2, choices.Count); Assert.Equal("https://example.invalid/hq.png", choices.Single(x => x.Id == 101).LogoUrl);
        Assert.Equal("/uploads/company-logos/other.svg", choices.Single(x => x.Id == 102).LogoUrl);
        Assert.Equal(101, CompanyContextService.SelectDefault(choices)!.Id); Assert.True(choices.Single(x => x.Id == 101).IsDefault);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, "301"), new(ClaimTypes.Role, "EMPLOYEE"), new(CompanyClaims.CompanyId, "101")], "LogoFixture"));
        var root = ModuleAuditNavigationMigrationTests.Root(); var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(ChooseCompanyModel).Assembly.GetName().Name, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Services.AddSingleton(new TestUser(principal));
        builder.Services.AddAuthentication("LogoFixture").AddScheme<AuthenticationSchemeOptions, Authentication>("LogoFixture", _ => { }); builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor(); builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(ChooseCompanyModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext()); builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>(); builder.Services.AddSingleton<ISystemThemeService, Theme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>(); builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ICompanyContextService, CompanyContextService>(); builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
        await using var host = builder.Build(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication(); host.UseAuthorization(); host.MapRazorPages(); await host.StartAsync();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
            var response = await client.GetAsync("/ChooseCompany"); var html = await response.Content.ReadAsStringAsync(); Assert.True(response.StatusCode == HttpStatusCode.OK, html);
            Assert.Contains("https://example.invalid/hq.png", html); Assert.Contains("/uploads/company-logos/other.svg", html); Assert.DoesNotContain("NEVER_EXPOSE", html); Assert.DoesNotContain("EXPIRED.png", html);
            Assert.Contains("data-company-initials", html); Assert.Contains("referrerpolicy=\"no-referrer\"", html); Assert.Contains("alt=\"\"", html);
            Assert.Contains("name=\"companyId\" value=\"101\"", html); Assert.Contains("handler=Switch", html); Assert.Contains("__RequestVerificationToken", html); Assert.Contains("Current", html); Assert.Contains("Default", html);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/js/company-choice.js")).StatusCode);
            using var anon = new HttpRequestMessage(HttpMethod.Get, "/ChooseCompany"); anon.Headers.Add("X-Anonymous", "true"); Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anon)).StatusCode);
            Assert.Equal(2, await db.UserCompanyAccesses.CountAsync()); Assert.Equal(4, await db.Companies.CountAsync());
        }
        finally { await host.StopAsync(); }
    }
}

public sealed class CompanyChoiceLogoIntegrationTestsHomeCompany(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Employee_defaults_to_home_company_even_with_hq_default_grant_and_keeps_extra_companies_switchable()
    {
        await using var db = fixture.NewContext();
        var now = DateTimeOffset.UtcNow;
        db.Companies.AddRange(
            new Company { Id = 101, CompanyCode = "HQ", CompanyName = "HQ Holdings Sdn Bhd", IsActive = true },
            new Company { Id = 102, CompanyCode = "OI", CompanyName = "Original Intelligence Sdn Bhd", IsActive = true },
            new Company { Id = 103, CompanyCode = "IR", CompanyName = "i-Ruma Sdn Bhd", IsActive = true });
        db.Employees.Add(new Employee { Id = 201, CompanyId = 102, FullName = "Home Company Staff", IsActive = true });
        db.Users.Add(new UserAccount { Id = 301, EmployeeId = 201, Email = "home-company@example.invalid", PasswordHash = "not used", IsActive = true, CreatedAt = now, UpdatedAt = now });
        db.UserCompanyAccesses.AddRange(
            new UserCompanyAccess { UserId = 301, CompanyId = 101, IsDefault = true },
            new UserCompanyAccess { UserId = 301, CompanyId = 103, IsDefault = false });
        await db.SaveChangesAsync();

        var choices = await new CompanyContextService(db).GetAllowedAsync(301);
        Assert.Equal(3, choices.Count);
        var selected = CompanyContextService.SelectDefault(choices);
        Assert.NotNull(selected);
        Assert.Equal(102, selected!.Id);
        Assert.True(selected.IsHomeCompany);
        Assert.Equal(102, choices.Single(x => x.IsDefault).Id);
        Assert.Contains(choices, x => x.Id == 101 && !x.IsDefault);
        Assert.Contains(choices, x => x.Id == 103 && !x.IsDefault);
    }
}
