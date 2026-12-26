using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HRMS.Tests;

public sealed class AssignedWorkHttpTests
{
    [Fact]
    public async Task Mixed_pending_work_renders_each_task_and_links_to_its_own_workflow()
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(AssignedWorkModel).Assembly.GetName().Name,
            ContentRootPath = root
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        builder.Services.AddAuthorization();
        builder.Services.AddRazorPages();
        builder.Services.AddTestLocalization();
        builder.Services.AddScoped(_ => new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().Options));
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>();
        builder.Services.AddSingleton<INavigationPermissionService, TestNavigation>();
        builder.Services.AddSingleton<ISystemThemeService, TestTheme>();
        builder.Services.AddSingleton<ISystemParameterService, TestSettings>();
        builder.Services.AddSingleton<IAssignedWorkService>(new TestWork([
            new(14, "team-appraisals", "Appraisal Later", "Annual cycle", new(2027, 1, 8), "Manager review"),
            new(22, "assigned-360-reviews", "Feedback Soon", "Team feedback", new(2027, 1, 3), "360° Feedback"),
            new(15, "review-subordinates", "Appraisal First", "Annual cycle", new(2027, 1, 1), "Review goals"),
            new(23, "assigned-360-reviews", "Feedback Later", "Team feedback", new(2027, 1, 5), "360° Feedback"),
        ]));

        await using var host = builder.Build();
        host.UseAuthentication();
        host.Use(async (context, next) =>
        {
            context.Items[SessionStamp.RequestUserItemKey] = new RequestUserSnapshot(1, null, true, null, null, false, null, null);
            await next(context);
        });
        host.UseAuthorization();
        host.MapRazorPages();
        host.MapGet("/test-sign-in", async (HttpContext context) =>
            await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Role, "EMPLOYEE")], CookieAuthenticationDefaults.AuthenticationScheme))));
        await host.StartAsync();

        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
        using var signIn = await client.GetAsync("/test-sign-in");
        signIn.EnsureSuccessStatusCode();
        using var response = await client.GetAsync("/Dashboard/employee/assigned-work");
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, html);
        var tbody = Regex.Match(html, "<tbody>(.*?)</tbody>", RegexOptions.Singleline).Groups[1].Value;
        var rows = Regex.Matches(tbody, "<tr>.*?</tr>", RegexOptions.Singleline).Select(row => row.Value).ToArray();
        Assert.Collection(rows,
            row => VerifyRow(row, "Appraisal First", "/appraisal/review-subordinates?Id=15"),
            row => VerifyRow(row, "Feedback Soon", "/feedback/assigned-360-reviews?Review=22"),
            row => VerifyRow(row, "Feedback Later", "/feedback/assigned-360-reviews?Review=23"),
            row => VerifyRow(row, "Appraisal Later", "/appraisal/team-appraisals?Id=14"));
        Assert.Contains("aria-label=\"4 pending reviews\"", html);
    }

    private static void VerifyRow(string row, string name, string link)
    {
        Assert.Contains(name, row);
        Assert.Contains(link, row, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class TestWork(IReadOnlyList<AssignedWorkItem> tasks) : IAssignedWorkService
    {
        public Task<IReadOnlyList<AssignedWorkItem>> PendingAsync(CancellationToken ct) =>
            Task.FromResult(AssignedWorkService.Order(tasks));
    }

    private sealed class TestNavigation(IRoleDashboardCatalog catalog) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<RoleDashboardDefinition?>(catalog.FindByRoleCode("EMPLOYEE")! with
            {
                Groups = [new DashboardNavGroup("KPI & Appraisal", "target", [new("Assigned to Me", "team-appraisals")]) { ModuleCode = "APPRAISAL" }]
            });
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default) =>
            Task.FromResult<ModuleAccess?>(null);
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) =>
            Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? actor, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class TestSettings : ISystemParameterService
    {
        public Task<SystemParameterRuntimeValues> GetRuntimeValuesAsync(CancellationToken ct = default) =>
            Task.FromResult(SystemParameterRuntimeValues.Defaults);
        public IReadOnlyList<string> Categories => throw new NotSupportedException();
        public IReadOnlySet<string> HrCategories => throw new NotSupportedException();
        public Task EnsureReadyAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task EnsureReadyForScopeAsync(long? companyId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> GetGlobalTimeZoneAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemParameterView>> GetSafeParametersAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemParameterView>> GetSafeParametersForScopeAsync(long? companyId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SystemSetting?> FindSafeSettingAsync(long id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SystemSetting?> FindSafeSettingForScopeAsync(long id, long? companyId, CancellationToken ct = default) => throw new NotSupportedException();
        public SystemParameterView? ToView(SystemSetting setting, IReadOnlyDictionary<long, string>? names = null) => throw new NotSupportedException();
        public string? ValidateValue(SystemParameterView parameter, string? value) => throw new NotSupportedException();
        public string NormalizeValue(SystemParameterView parameter, string value) => throw new NotSupportedException();
        public string ReplaceValue(SystemSetting setting, string value) => throw new NotSupportedException();
    }
}
