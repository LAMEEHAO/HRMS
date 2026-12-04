using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Pages.Dashboard;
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

public sealed partial class ModuleAuditTrailTests
{
    // These fictional authentication headers exist only in this test host, never in HRMS.
    private sealed record FixtureIdentity(ModuleAuditTestSetup.Bundle Allowed, ModuleAuditTestSetup.Bundle Denied, ModuleAuditTestSetup.Bundle Admin);
    private sealed class AuditAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, FixtureIdentity identity)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.ContainsKey("X-Audit-Anonymous")) return Task.FromResult(AuthenticateResult.NoResult());
            var principal = Request.Headers.ContainsKey("X-Audit-Admin") ? identity.Admin.User
                : Request.Headers.ContainsKey("X-Audit-Denied") ? identity.Denied.User : identity.Allowed.User;
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
    private sealed class AuditTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Seven_real_Razor_pages_enforce_direct_URL_permissions_read_only_requests_and_safe_details()
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var allowed = await ModuleAuditTestSetup.CreateAsync(db, co.Id); var denied = await ModuleAuditTestSetup.CreateAsync(db, co.Id);
        var admin = await ModuleAuditTestSetup.CreateAsync(db, co.Id, admin: true);
        var recordIds = new Dictionary<string, long>(); var recordId = 700000L;
        foreach (var item in AuditTrailCatalog.All)
        {
            await ModuleAuditTestSetup.Grant(db, allowed, item.Slug, co.Id);
            recordIds[item.Slug] = ++recordId;
            for (var i = 0; i < 27; i++)
            {
                var log = Event(co.Id, item.EntityTypes.First(t => t != "Recruitment"),
                    "{\"password\":\"NEVER_SHOW_PASSWORD\",\"reason\":\"NEVER_SHOW_REASON\",\"changes\":[{\"field\":\"Rate\",\"newValue\":12345},{\"field\":\"Status\",\"newValue\":\"AUDIT_CONTENT_CHECK\"},{\"field\":\"IsActive\",\"newValue\":true}]}", entity: recordId);
                log.UserId = allowed.UserId; db.Add(log); recordId++;
            }
        }
        await db.SaveChangesAsync(); var before = await db.AuditLogs.CountAsync();
        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(AuditTrailModel).Assembly.GetName().Name, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new FixtureIdentity(allowed, denied, admin));
        builder.Services.AddAuthentication("AuditFixture").AddScheme<AuthenticationSchemeOptions, AuditAuthentication>("AuditFixture", _ => { }); builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor(); builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(AuditTrailModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext()); builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>(); builder.Services.AddSingleton<ISystemThemeService, AuditTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>(); builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<AuditTrailReadService>();
        builder.Services.AddScoped<INavigationPermissionService>(sp => ModuleAuditTestSetup.Services(sp.GetRequiredService<HrmsLogin.Data.HrmsDbContext>(), allowed.UserId, allowed.RoleId,
            allowed.User.FindFirstValue(ClaimTypes.Role)!, co.Id, sp.GetRequiredService<IHttpContextAccessor>()).Navigation);
        await using var host = builder.Build(); host.UseDeveloperExceptionPage(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication(); host.UseAuthorization(); host.UseMiddleware<DatabaseNavigationAccessMiddleware>(); host.MapRazorPages();
        host.MapGet("/fixture-csrf", (Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf, HttpContext context) => csrf.GetAndStoreTokens(context).RequestToken!).RequireAuthorization();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
            var dashboard = (await allowed.Navigation.GetDefinitionAsync(allowed.User))!.Slug;
            // Appraisal audit requires company authorization and sensitive grants;
            // this legacy fixture must reject it (asserted separately below).
            foreach (var module in AuditTrailCatalog.All.Where(m => m.Code != "APPRAISAL_AUDIT_TRAIL").OrderByDescending(m => m.Reused))
            {
                var path = module.Slug == "payroll-audit" ? "/Payroll/PayrollAudit" : module.Slug == "leave-setup-audit" ? "/Leave/LeaveSetupAudit" : "/Dashboard/audit-fixture/audit-trail/" + module.Slug;
                var response = await client.GetAsync(path); var html = await response.Content.ReadAsStringAsync(); Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode}\n{html}");
                Assert.True(response.Headers.CacheControl!.NoStore);
                Assert.Contains("Audit Trail", html); Assert.Contains("Coverage notice", html); Assert.Contains("Summaries only", html); Assert.Contains("Asia/Kuala_Lumpur", html);
                Assert.Contains("View event", html); Assert.DoesNotContain("NEVER_SHOW", html); Assert.DoesNotContain("12345", html); Assert.DoesNotContain("Global System Setup only", html);
                Assert.Contains("name=\"Filter.From\"", html); Assert.Contains("aria-label=\"Audit events\"", html);
                Assert.Contains("audit-timeline", html);
                if (module.Slug == "payroll-audit")
                {
                    var dayLink = Regex.Match(html, """href="([^"]+)" role="button" data-audit-link data-audit-day="([\d-]+)" title=""");
                    Assert.True(dayLink.Success);
                    var day = dayLink.Groups[2].Value;
                    var emptyDay = await client.GetStringAsync(WebUtility.HtmlDecode(dayLink.Groups[1].Value));
                    Assert.Contains("No events match these filters", emptyDay);
                    Assert.Matches($"data-audit-day=\"{day}\"[^>]*aria-pressed=\"true\"", emptyDay);
                    const string barHeight = "--audit-bar-height:[\\d.]+%";
                    var originalHeights = Regex.Matches(html, barHeight).Select(match => match.Value).ToArray();
                    Assert.Equal(14, originalHeights.Length);
                    Assert.Contains(originalHeights, height => height == "--audit-bar-height:100%");
                    Assert.Equal(originalHeights, Regex.Matches(emptyDay, barHeight).Select(match => match.Value).ToArray());
                }
                var table = await client.GetStringAsync(path + "?Filter.View=table&Filter.PageSize=10&Filter.Ascending=true");
                Assert.Contains("scope=\"col\"", table);
                Assert.Contains("aria-sort=\"ascending\"", table);
                Assert.Equal(10, Regex.Matches(table, "data-audit-key=").Count);
                // Follow the actual sidebar entry, including its redirect/query, not only a clean direct URL.
                var menu = await client.GetAsync("/Dashboard/" + dashboard + "/module/" + module.Slug);
                Assert.Equal(HttpStatusCode.Redirect, menu.StatusCode);
                var opened = await client.GetAsync(menu.Headers.Location);
                Assert.True(opened.StatusCode == HttpStatusCode.OK, module.Slug + " menu redirected to " + menu.Headers.Location + " and returned " + opened.StatusCode);
                Assert.Contains("View event", await opened.Content.ReadAsStringAsync());
                Assert.Equal(25, Regex.Matches(html, "data-audit-key=").Count);
                var next = await client.GetStringAsync(path + "?Filter.Scope=company&Filter.PageNumber=2");
                Assert.Equal(2, Regex.Matches(next, "data-audit-key=").Count);
                var filtered = await client.GetStringAsync(path + "?Filter.Scope=company&Filter.Search=" + recordIds[module.Slug]);
                Assert.Single(Regex.Matches(filtered, "data-audit-key=").Cast<Match>());
                Assert.Contains("Record " + recordIds[module.Slug], filtered);
                using var detailsRequest = new HttpRequestMessage(HttpMethod.Get, path + "?Filter.Search=" + recordIds[module.Slug]);
                detailsRequest.Headers.Add("X-Audit-Admin", "true");
                var detailsResponse = await client.SendAsync(detailsRequest);
                Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);
                var detailsHtml = await detailsResponse.Content.ReadAsStringAsync();
                Assert.Contains("Permitted recorded changes", detailsHtml);
                Assert.DoesNotContain("NEVER_SHOW", detailsHtml);
                if (module.Slug == "payroll-audit") Assert.Contains(">12345<", detailsHtml);
                // Old bookmarks must not bind another page's unprefixed Scope into Filter.Scope.
                foreach (var legacyScope in new[] { "Own", "full", "global" })
                {
                    var oldLink = await client.GetAsync(path + "?roleDashboard=" + dashboard + "&scope=" + legacyScope);
                    Assert.True(oldLink.StatusCode == HttpStatusCode.OK, module.Slug + " rejected legacy scope=" + legacyScope);
                }
                var csrf = await client.GetStringAsync("/fixture-csrf");
                Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = csrf }))).StatusCode);
                using var deny = new HttpRequestMessage(HttpMethod.Get, path); deny.Headers.Add("X-Audit-Denied", "true"); Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(deny)).StatusCode);
                using var anon = new HttpRequestMessage(HttpMethod.Get, path); anon.Headers.Add("X-Audit-Anonymous", "true"); Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anon)).StatusCode);
                Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path + "?Filter.Scope=global")).StatusCode);
                Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(path + "?Filter.Actor=not-a-number")).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path + "?handler=Export")).StatusCode);
            }
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/Dashboard/audit-fixture/audit-trail/appraisal-audit-trail")).StatusCode);
            var ordinarySlug = (await allowed.Navigation.GetDefinitionAsync(allowed.User))!.Slug;
            var redirect = await client.GetAsync("/Dashboard/" + ordinarySlug + "/module/asset-audit-trail");
            Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
            Assert.Equal("/Dashboard/" + ordinarySlug + "/audit-trail/asset-audit-trail", redirect.Headers.Location!.OriginalString);
            Assert.Equal(before, await db.AuditLogs.CountAsync());
        }
        finally { await host.StopAsync(); }
    }
}
