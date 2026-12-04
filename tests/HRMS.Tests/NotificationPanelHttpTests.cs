using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class NotificationTests
{
    private sealed record PanelIdentity(ClaimsPrincipal User);
    private sealed class PanelAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, PanelIdentity identity)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(Request.Headers.ContainsKey("X-Panel-Anonymous")
            ? AuthenticateResult.NoResult() : AuthenticateResult.Success(new AuthenticationTicket(identity.User, Scheme.Name)));
    }
    private sealed class PanelTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }
    [Fact]
    public async Task Real_notification_page_renders_both_panels_and_preserves_paging_ownership_CSRF_and_read_only_open()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db);
        var leave = new LeaveApplication { UserId = s.Requester.ToString(), ApproverUserId = s.First.ToString(), Status = "Pending", FromDate = DateTime.Today, ToDate = DateTime.Today };
        db.Add(leave); await db.SaveChangesAsync();
        for (var i = 0; i < 8; i++) db.NotificationRecipients.Add(new NotificationRecipient { UserId = s.Requester, CompanyId = s.Company,
            EntityType = nameof(LeaveApplication), EntityId = leave.Id, ModuleSlug = "my-leave", Category = "leave", Title = "Leave request updated " + i,
            Summary = "Your leave request status has changed. Open My Leave for details.", DeduplicationKey = "panel:" + s.Company + ":" + i, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-i) });
        var foreign = new NotificationRecipient { UserId = s.First, CompanyId = s.Company, EntityType = nameof(LeaveApplication), EntityId = leave.Id,
            ModuleSlug = "leave-approval", Category = "leave", DeduplicationKey = "panel:foreign:" + s.Company, Title = "Foreign notification", CreatedAt = DateTimeOffset.UtcNow };
        db.Add(foreign); await db.SaveChangesAsync(); var beforeMail = await db.Set<RecruitmentEmail>().CountAsync();
        var principal = User(s.Requester, s.Company); var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(NotificationsModel).Assembly.GetName().Name,
            ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new PanelIdentity(principal));
        builder.Services.AddAuthentication("PanelFixture").AddScheme<AuthenticationSchemeOptions, PanelAuthentication>("PanelFixture", _ => { });
        builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor();
        builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages(o => o.Conventions.AuthorizeFolder("/Dashboard")).AddApplicationPart(typeof(NotificationsModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext()); builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>(); builder.Services.AddSingleton<ISystemThemeService, PanelTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>(); builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<INavigationPermissionService>(_ => new TestNavigation
        {
            Menu = new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER")! with
            {
                Groups = [new DashboardNavGroup("Self service", "user", [new DashboardNavItem("My Leave", "my-leave")])]
            }
        });
        builder.Services.AddScoped<NotificationAccess>(); builder.Services.AddScoped<NotificationInbox>(); builder.Services.AddSingleton<IHubContext<NotificationHub>>(new FakeHub());
        await using var host = builder.Build(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication(); host.UseAuthorization(); host.MapRazorPages();
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
            const string path = "/Dashboard/hr-manager/notifications";
            var page = await client.GetAsync(path); var html = await page.Content.ReadAsStringAsync(); Assert.True(page.StatusCode == HttpStatusCode.OK, html);
            Assert.True(page.Headers.CacheControl!.NoStore); Assert.Contains("data-dashboard-help-content", html); Assert.Contains("Help & support", WebUtility.HtmlDecode(html));
            Assert.Contains("data-header-panel-toggle", html); Assert.Contains("Latest five notifications", html); Assert.Contains("View all notifications", html);
            Assert.Contains("Support contacts have not been configured", html); Assert.Contains("does not approve", html);
            foreach (var asset in new[] { "/js/dashboard-panels.js", "/js/notifications.js", "/css/dashboard-panels.css", "/css/notifications.css" }) Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(asset)).StatusCode);
            async Task<JsonElement> Inbox(string query)
            {
                var response = await client.GetAsync(path + "?handler=Inbox&" + query); Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
            }
            var list = await Inbox("size=5&read=unread&companyId=999999&userId=999999");
            Assert.Equal(8, list.GetProperty("unreadCount").GetInt32()); Assert.Equal(5, list.GetProperty("items").GetArrayLength());
            Assert.Equal(2, list.GetProperty("pages").GetInt32()); Assert.Equal(3, (await Inbox("size=5&page=2")).GetProperty("items").GetArrayLength());
            var all = await Inbox("size=20"); Assert.Equal(8, all.GetProperty("items").GetArrayLength());
            // Optional generated fixture artifacts for local, fictional-data-only browser QA.
            var capture = Environment.GetEnvironmentVariable("HRMS_PANEL_CAPTURE");
            if (capture != null && Directory.Exists(capture) && Path.GetFileName(capture).StartsWith("hrms-header-panels-qa.", StringComparison.Ordinal))
            {
                Directory.CreateDirectory(capture);
                await File.WriteAllTextAsync(Path.Combine(capture, "index.html"), html);
                await File.WriteAllTextAsync(Path.Combine(capture, "inbox.json"), all.GetRawText());
            }
            var id = list.GetProperty("items")[0].GetProperty("id").GetInt64();
            var opened = await client.GetAsync(path + "?handler=Open&id=" + id); Assert.Equal(HttpStatusCode.Redirect, opened.StatusCode);
            Assert.Null(await db.NotificationRecipients.Where(x => x.Id == id).Select(x => x.ReadAt).SingleAsync());
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path + "?handler=Open&id=" + foreign.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path + "?handler=Read", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = id.ToString(), ["read"] = "true" }))).StatusCode);
            var csrf = WebUtility.HtmlDecode(Regex.Match(html, "data-token=\"([^\"]+)\"").Groups[1].Value); Assert.NotEmpty(csrf);
            async Task<HttpStatusCode> Read(long record, string handler = "Read")
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, path + "?handler=" + handler) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = record.ToString(), ["read"] = "true" }) };
                request.Headers.Add("RequestVerificationToken", csrf); return (await client.SendAsync(request)).StatusCode;
            }
            Assert.Equal(HttpStatusCode.NotFound, await Read(foreign.Id)); Assert.Equal(HttpStatusCode.OK, await Read(id));
            Assert.Equal(7, (await Inbox("size=5&read=unread")).GetProperty("total").GetInt32());
            Assert.Equal("Pending", await db.LeaveApplications.Where(x => x.Id == leave.Id).Select(x => x.Status).SingleAsync());
            Assert.Equal(HttpStatusCode.OK, await Read(0, "ReadAll")); Assert.Equal(0, (await Inbox("read=unread")).GetProperty("total").GetInt32());
            Assert.Equal(8, (await Inbox("size=20")).GetProperty("items").GetArrayLength());
            Assert.Null(await db.NotificationRecipients.Where(x => x.Id == foreign.Id).Select(x => x.ReadAt).SingleAsync());
            using var anonymous = new HttpRequestMessage(HttpMethod.Get, path); anonymous.Headers.Add("X-Panel-Anonymous", "true"); Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anonymous)).StatusCode);
            Assert.Equal(beforeMail, await db.Set<RecruitmentEmail>().CountAsync());
        }
        finally { await host.StopAsync(); }
    }
}
