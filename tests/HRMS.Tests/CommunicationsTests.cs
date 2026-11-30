using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class CommunicationsTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Saved_announcement_and_circular_are_projected_by_company_and_email_requires_a_separate_command()
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        var company = ModuleAuditTestSetup.Company();
        var otherCompany = ModuleAuditTestSetup.Company();
        long userId;
        await using (var db = fixture.NewContext())
        {
            db.AddRange(company, otherCompany);
            await db.SaveChangesAsync();
            var employee = new Employee { CompanyId = company.Id, FullName = "Example employee", IsActive = true };
            db.Add(employee);
            await db.SaveChangesAsync();
            var user = new UserAccount { EmployeeId = employee.Id, Email = "comms@example.invalid", IsActive = true };
            db.Add(user);
            await db.SaveChangesAsync();
            userId = user.Id;
            await db.Database.ExecuteSqlRawAsync("""
                DROP TABLE dbo.communication_read, dbo.communication_history, dbo.communication_file,
                    dbo.communication_delivery, dbo.communication_audience, dbo.communication_templates, dbo.communication_items;
                """);
            var migration = await File.ReadAllTextAsync(Path.Combine(root, "Database/209_Communications.sql"));
            await db.Database.ExecuteSqlRawAsync(migration);
            await db.Database.ExecuteSqlRawAsync(migration);
            Assert.Equal(3, await db.Set<CommunicationTemplate>().CountAsync());
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(CommunicationsModel).Assembly.GetName().Name,
            ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new Identity(userId, company.Id, otherCompany.Id));
        builder.Services.AddAuthentication("CommsTest").AddScheme<AuthenticationSchemeOptions, RequestAuthentication>("CommsTest", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddLocalization();
        builder.Services.AddSingleton(new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root, "Resources", "i18n")));
        builder.Services.AddRazorPages();
        builder.Services.AddScoped(_ => fixture.NewContext());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>();
        builder.Services.AddSingleton<ISystemThemeService, TestTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>();
        builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>();
        builder.Services.AddScoped<INavigationPermissionService, TestNavigation>();
        builder.Services.AddScoped<CommunicationsService>();
        var mail = new RecordingEmailSender();
        builder.Services.AddSingleton<IHrmsEmailSender>(mail);
        builder.Services.Configure<NotificationOptions>(o => o.PublicBaseUrl = "https://hrms.example.invalid/");
        await using var host = builder.Build();
        host.UseRouting();
        host.UseAuthentication();
        host.UseAuthorization();
        host.MapRazorPages();
        await host.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };

        const string announcements = "/Dashboard/hr-manager/communications/announcements";
        const string circulars = "/Dashboard/hr-manager/communications/circulars";
        string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        var admin = await client.GetStringAsync(announcements);
        Assert.Contains("New announcement", admin);
        Assert.Contains("Publication schedule", admin);
        var token = Token(admin);
        Assert.NotEmpty(token);
        var data = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token, ["Input.Title"] = "Planned maintenance", ["Input.Message"] = "Service window",
            ["Input.Category"] = "Important", ["Input.CompanyIds"] = company.Id.ToString(), ["Input.ConfirmedCount"] = "1", ["intent"] = "publish"
        };
        using var saved = await client.PostAsync(announcements + "?handler=Save", new FormUrlEncodedContent(data));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var announcementDetails = saved.Headers.Location!.OriginalString;
        var detailHtml = await client.GetStringAsync(announcementDetails);
        Assert.Contains("Will send to 1 employee", detailHtml);
        Assert.Empty(mail.Messages);

        using (var queued = await client.PostAsync(announcementDetails.Split('?')[0] + "?handler=Email",
            new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = Token(detailHtml), ["count"] = "1" })))
            Assert.Equal(HttpStatusCode.Redirect, queued.StatusCode);
        await using (var db = fixture.NewContext())
        {
            var delivery = Assert.Single(await db.Set<CommunicationDelivery>().ToListAsync());
            Assert.Equal("Queued", delivery.State);
            Assert.Equal(company.Id, delivery.CompanyId);
            Assert.Contains("area=employee", delivery.Link);
        }

        var circularAdmin = await client.GetStringAsync(circulars);
        using var upload = new MultipartFormDataContent();
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(circularAdmin), ["Input.Title"] = "Workplace circular", ["Input.Category"] = "HR",
            ["Input.Reference"] = "HR-101", ["Input.EffectiveDate"] = "2026-11-27", ["Input.CompanyIds"] = company.Id.ToString(),
            ["Input.ConfirmedCount"] = "1", ["Input.CreateAnnouncement"] = "true", ["intent"] = "publish"
        }) upload.Add(new StringContent(value), key);
        upload.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.5\n%%EOF")), "Input.MainPdf", "circular.pdf");
        using var published = await client.PostAsync(circulars + "?handler=Save", upload);
        Assert.Equal(HttpStatusCode.Redirect, published.StatusCode);
        var wizard = await client.GetStringAsync(published.Headers.Location!.OriginalString);
        Assert.Contains("data-comms-open=\"true\"", wizard);
        Assert.Contains("Workplace circular", wizard);

        await using var check = fixture.NewContext();
        var circular = await check.Set<CommunicationItem>().SingleAsync(i => i.Kind == "circulars");
        var file = await check.Set<CommunicationFile>().SingleAsync();
        var download = $"{circulars}/{circular.Id}?handler=File&file={file.Id}&inline=true";
        client.DefaultRequestHeaders.Add("X-Employee", "true");
        var employeeHtml = await client.GetStringAsync(announcements);
        Assert.Contains("Planned maintenance", employeeHtml);
        Assert.DoesNotContain("New announcement", employeeHtml);
        data["__RequestVerificationToken"] = token;
        using var rejected = await client.PostAsync(announcements + "?handler=Save", new FormUrlEncodedContent(data));
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        var readHtml = await client.GetStringAsync(announcementDetails.Split('?')[0] + "?area=employee");
        Assert.Contains("announcement-detail", readHtml);
        var library = await client.GetStringAsync(circulars);
        Assert.Contains("November 2026", library);
        Assert.Contains("HR-101", library);
        Assert.Contains("Circular PDF viewer", await client.GetStringAsync($"{circulars}/{circular.Id}"));
        Assert.Equal("application/pdf", (await client.GetAsync(download)).Content.Headers.ContentType?.MediaType);
        client.DefaultRequestHeaders.Add("X-Other-Company", "true");
        Assert.DoesNotContain("Planned maintenance", await client.GetStringAsync(announcements));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(download)).StatusCode);
    }

    private sealed record Identity(long UserId, long CompanyId, long OtherCompanyId);
    private sealed class RequestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder, Identity identity) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var company = Request.Headers.ContainsKey("X-Other-Company") ? identity.OtherCompanyId : identity.CompanyId;
            var user = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, identity.UserId.ToString()),
                new Claim(ClaimTypes.Role, "HR_MANAGER"),
                new Claim(CompanyClaims.CompanyId, company.ToString())
            ], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, Scheme.Name)));
        }
    }

    private sealed class TestNavigation(IHttpContextAccessor http) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? code) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default)
        {
            var manage = http.HttpContext?.Request.Headers.ContainsKey("X-Employee") != true;
            return Task.FromResult<ModuleAccess?>(slug is "announcements" or "circulars"
                ? new(1, slug, slug, slug, "Communications", manage, manage, manage, manage, false, false) : null);
        }
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) =>
            Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task SetThemeAsync(string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
