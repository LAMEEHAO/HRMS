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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class ProfileImageTests
{
    private sealed record WebIdentity(ClaimsPrincipal Owner, ClaimsPrincipal Other);
    private sealed class PictureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, WebIdentity identities)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(Request.Headers.ContainsKey("X-Anonymous") ? AuthenticateResult.NoResult()
            : AuthenticateResult.Success(new AuthenticationTicket(Request.Headers.ContainsKey("X-Other") ? identities.Other : identities.Owner, Scheme.Name)));
    }
    private sealed class PictureTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? user, CancellationToken ct = default) => throw new NotSupportedException();
    }
    [Fact]
    public async Task Real_pages_upload_CSRF_image_authorization_replacement_and_company_logo_rendering()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var root = ModuleAuditNavigationMigrationTests.Root();
        // SQL views are not part of EnsureCreated. This read-only empty view exists only in this disposable fixture.
        await db.Database.ExecuteSqlRawAsync("CREATE OR ALTER VIEW dbo.hrms_employee_integrity_issues AS SELECT id AS employee_id,company_id,CAST(N'' AS nvarchar(50)) AS issue_code,CAST(N'' AS nvarchar(400)) AS issue FROM dbo.employees WHERE 1=0");
        var navigation = new NotificationTests.TestNavigation();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(PictureModel).Assembly.GetName().Name, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(new WebIdentity(Principal(s.Actor, s.Company), Principal(s.Other, s.Company)));
        builder.Services.AddAuthentication("ImageFixture").AddScheme<AuthenticationSchemeOptions, PictureAuthentication>("ImageFixture", _ => { });
        var translationCatalog = new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root, "Resources", "i18n"));
        HrmsLogin.Services.Localization.Loc.Initialize(translationCatalog);
        builder.Services.AddSingleton(translationCatalog);
        builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory, HrmsLogin.Services.Localization.JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(Microsoft.Extensions.Localization.IStringLocalizer<>), typeof(Microsoft.Extensions.Localization.StringLocalizer<>));
        builder.Services.AddTransient<Microsoft.Extensions.Localization.IStringLocalizer>(sp => sp.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<HrmsLogin.Services.Localization.UserLanguagePreferenceService>();
        builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor(); builder.Services.AddRazorPages().AddApplicationPart(typeof(PictureModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext()); builder.Services.AddSingleton<IDataProtectionProvider>(Keys);
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>(); builder.Services.AddSingleton<ISystemThemeService, PictureTheme>();
        builder.Services.AddSingleton<INavigationPermissionService>(navigation); builder.Services.AddScoped<ICompanyContextService, CompanyContextService>(); builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
        builder.Services.AddScoped<ICompanySchemaService, CompanySchemaService>(); builder.Services.AddScoped<ProfileImageService>(); builder.Services.AddScoped<HrSetupWriteService>();
        builder.Services.AddScoped<ProfileDisplayNameService>();
        builder.Services.AddSingleton<Microsoft.AspNetCore.Identity.IPasswordHasher<UserAccount>>(SqlServerFixture.Hasher);
        builder.Services.Configure<HrmsLogin.Options.AuthenticationOptions>(_ => { }); builder.Services.AddScoped<PasswordChangeService>();
        builder.Services.AddScoped<EmployeeLifecycleService>(); builder.Services.AddScoped<AddEmployeeAccessService>(); builder.Services.AddScoped<AccountAdministrationService>();
        builder.Services.AddScoped(sp => PersonalDataProtector.CreateForStandaloneVerifier(Keys, sp.GetRequiredService<IWebHostEnvironment>()));
        await using var host = builder.Build(); host.UseDeveloperExceptionPage(); host.UseStaticFiles(); host.UseMiddleware<HrmsLogin.Services.Localization.TranslationScriptMiddleware>(); host.UseMiddleware<HrmsLogin.Services.Localization.RequestLanguageMiddleware>(); host.UseRouting(); host.UseAuthentication(); host.UseAuthorization(); host.UseMiddleware<DatabaseNavigationAccessMiddleware>(); host.MapRazorPages();
        await host.StartAsync();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
            const string profile = "/Dashboard/hr-manager/my-profile";
            const string settings = "/Dashboard/hr-manager/profile-settings";
            var page = await client.GetAsync(profile); var html = await page.Content.ReadAsStringAsync(); Assert.True(page.StatusCode == HttpStatusCode.OK, html);
            Assert.Contains("Edit profile", html); Assert.DoesNotContain("data-picture-editor", html); Assert.DoesNotContain("Save display name", html);
            html = await client.GetStringAsync(settings); Assert.DoesNotContain("data-picture-editor", html); Assert.Contains("Profile pictures are managed by HR", html); Assert.Contains("picture-editor.js", html);
            var csrf = WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value); Assert.NotEmpty(csrf);
            Assert.Contains("data-photo-dialog", html); Assert.Contains("profile-photo-viewer.js", html); Assert.Contains("Save display name", html);
            var originalEmail = await db.Users.Where(x => x.Id == s.Actor).Select(x => x.Email).SingleAsync();
            async Task<HttpResponseMessage> Rename(string? name, string? expected, bool csrfToken = true, string? header = null)
            {
                var data = new Dictionary<string, string> { ["displayName"] = name ?? "", ["expectedName"] = expected ?? "", ["userId"] = s.Other.ToString(), ["employeeId"] = s.OtherEmployee.ToString(), ["email"] = "must-not-change@example.invalid" };
                if (csrfToken) data["__RequestVerificationToken"] = csrf;
                using var request = new HttpRequestMessage(HttpMethod.Post, settings + "?handler=ChangeDisplayName") { Content = new FormUrlEncodedContent(data) };
                if (header != null) request.Headers.Add(header, "true"); return await client.SendAsync(request);
            }
            Assert.Equal(HttpStatusCode.BadRequest, (await Rename("Friendly Person", null, false)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Rename("Friendly Person", null, header: "X-Anonymous")).StatusCode);
            var invalidName = await Rename("<script>", null); Assert.Equal(HttpStatusCode.OK, invalidName.StatusCode); Assert.Contains("Control characters and markup", await invalidName.Content.ReadAsStringAsync());
            navigation.Edit = false;
            var renamed = await Rename("Friendly Person", null); var renamedBody = await renamed.Content.ReadAsStringAsync(); Assert.True(renamed.StatusCode == HttpStatusCode.Redirect, renamedBody);
            Assert.Equal("Friendly Person", await db.Users.Where(x => x.Id == s.Actor).Select(x => x.DisplayName).SingleAsync()); Assert.Null(await db.Users.Where(x => x.Id == s.Other).Select(x => x.DisplayName).SingleAsync());
            Assert.Equal(originalEmail, await db.Users.Where(x => x.Id == s.Actor).Select(x => x.Email).SingleAsync());
            html = await client.GetStringAsync(profile); Assert.Contains("Friendly Person", html); Assert.Contains("Employee record: Fictional employee 2", html); Assert.Contains("Hr Manager", html);
            var stale = await Rename("Stale Person", null); Assert.Contains("another session", await stale.Content.ReadAsStringAsync());
            navigation.Allowed = false; Assert.Equal(HttpStatusCode.Forbidden, (await Rename("Blocked Person", "Friendly Person")).StatusCode); navigation.Allowed = true;
            Assert.Equal(HttpStatusCode.Redirect, (await Rename("", "Friendly Person")).StatusCode); navigation.Edit = true;
            async Task<HttpResponseMessage> Upload(string kind, long id, string version, string? token = null, string role = "hr-manager", byte[]? bytes = null, string zoom = "1", string rotation = "0", string panX = "0", string panY = "0")
            {
                var form = new MultipartFormDataContent { { new ByteArrayContent(bytes ?? PictureFixture.Bytes()), "picture", "photo.png" }, { new StringContent(version), "version" }, { new StringContent(rotation), "rotation" }, { new StringContent(zoom), "zoom" }, { new StringContent(panX), "panX" }, { new StringContent(panY), "panY" } };
                if (token != null) form.Add(new StringContent(token), "__RequestVerificationToken");
                return await client.PostAsync($"/Dashboard/{role}/pictures/{kind}/{id}", form);
            }
            var version = await Version(db, s.Employee);
            var otherVersion = await Version(db, s.OtherEmployee);
            Assert.Equal(HttpStatusCode.BadRequest, (await Upload("employee", s.Employee, version)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Upload("employee", s.Employee, version, csrf, "employee")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Upload("employee", s.Employee, version, csrf, bytes: [1, 2, 3])).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Upload("employee", s.Employee, version, csrf, zoom: "NaN")).StatusCode);
            // HR with employee-list Edit can upload photos for another employee in the same company.
            var otherUpload = await Upload("employee", s.OtherEmployee, otherVersion, csrf);
            Assert.True(otherUpload.StatusCode == HttpStatusCode.OK, await otherUpload.Content.ReadAsStringAsync());
            var upload = await Upload("employee", s.Employee, version, csrf); var body = await upload.Content.ReadAsStringAsync(); Assert.True(upload.StatusCode == HttpStatusCode.OK, body);
            var saved = JsonSerializer.Deserialize<SavedPicture>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var image = await client.GetAsync(saved.Url); Assert.Equal(HttpStatusCode.OK, image.StatusCode); Assert.Equal("image/png", image.Content.Headers.ContentType!.MediaType); Assert.True(image.Headers.CacheControl!.NoStore); Assert.Contains("nosniff", image.Headers.GetValues("X-Content-Type-Options"));
            using var permittedViewer = new HttpRequestMessage(HttpMethod.Get, saved.Url); permittedViewer.Headers.Add("X-Other", "true"); Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(permittedViewer)).StatusCode);
            var directoryPath = "/Dashboard/hr-manager/employee-directory/company";
            var directoryPage = await client.GetAsync(directoryPath); var directoryHtml = await directoryPage.Content.ReadAsStringAsync(); Assert.True(directoryPage.StatusCode == HttpStatusCode.OK, directoryHtml);
            Assert.Contains("data-photo-viewer", directoryHtml); Assert.Contains("data-picture-owner=\"employee-" + s.Employee, directoryHtml);
            var detailsHtml = await client.GetStringAsync(directoryPath + "?mode=details&id=" + s.OtherEmployee);
            Assert.Contains("data-picture-editor", detailsHtml); Assert.Contains("data-picture-id=\"" + s.OtherEmployee + "\"", detailsHtml);
            var editHtml = await client.GetStringAsync(directoryPath + "?mode=edit&id=" + s.OtherEmployee);
            Assert.Contains("data-picture-editor", editHtml); Assert.Contains("is-employee-avatar", editHtml);
            Assert.Equal(137, (await image.Content.ReadAsByteArrayAsync())[0]);
            using var anonymous = new HttpRequestMessage(HttpMethod.Get, saved.Url); anonymous.Headers.Add("X-Anonymous", "true"); Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anonymous)).StatusCode);
            navigation.OnlyModule = "my-profile";
            using var foreign = new HttpRequestMessage(HttpMethod.Get, saved.Url); foreign.Headers.Add("X-Other", "true"); Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(foreign)).StatusCode);
            navigation.Edit = false; html = await client.GetStringAsync(settings); Assert.DoesNotContain("data-picture-editor", html);
            var editPersonal = await client.PostAsync(profile + "?handler=SavePersonal", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = csrf, ["personal.FullName"] = "Must not change" }));
            Assert.Equal(HttpStatusCode.Forbidden, editPersonal.StatusCode);
            // Non-HR / self-service users cannot upload even their own photo.
            Assert.Equal(HttpStatusCode.Forbidden, (await Upload("employee", s.Employee, saved.Version, csrf)).StatusCode);
            navigation.Allowed = false; Assert.Equal(HttpStatusCode.Forbidden, (await Upload("employee", s.Employee, saved.Version, csrf)).StatusCode); navigation.Allowed = true;
            // HR with employee-list Edit can replace an employee's photo and revoke the old URL.
            navigation.Edit = true; navigation.OnlyModule = "employee-list";
            var updated = await Upload("employee", s.Employee, saved.Version, csrf, zoom: "3", rotation: "90", panX: "1", panY: "1"); Assert.Equal(HttpStatusCode.OK, updated.StatusCode); Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(saved.Url)).StatusCode);
            var updatedSaved = JsonSerializer.Deserialize<SavedPicture>(await updated.Content.ReadAsStringAsync(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            var origBytes = await image.Content.ReadAsByteArrayAsync();
            var updatedBytes = await (await client.GetAsync(updatedSaved.Url)).Content.ReadAsByteArrayAsync();
            Assert.NotEqual(origBytes, updatedBytes);
            using (var origBmp = SkiaSharp.SKBitmap.Decode(origBytes))
            using (var updBmp = SkiaSharp.SKBitmap.Decode(updatedBytes))
            {
                // Original 200x100 (left=red, right=blue) at zoom=1 rot=0 has red on left, blue on right.
                // At rot=90 zoom=3 panX=1 panY=1, top-left red rotates to top-right and pans down/right -> center pixel is red!
                Assert.True(updBmp.GetPixel(256, 256).Red > 240 && updBmp.GetPixel(256, 256).Blue < 10, $"Expected red center, got {updBmp.GetPixel(256, 256)}");
            }
            navigation.OnlyModule = null;
            html = await client.GetStringAsync(profile); Assert.Contains("data-picture-owner=\"employee-" + s.Employee, html); Assert.Contains("/ProfileImages/", html);

            // Match the production index so the test catches a primary-contact swap in the wrong write order.
            await db.Database.ExecuteSqlRawAsync("""
                CREATE UNIQUE INDEX UX_employee_emergency_primary
                ON dbo.employee_emergency_contacts(employee_id) WHERE is_primary=1;
                """);
            async Task SaveProfileSection(string handler, Dictionary<string, string> fields)
            {
                fields["__RequestVerificationToken"] = csrf;
                using var response = await client.PostAsync(profile + "?handler=" + handler, new FormUrlEncodedContent(fields));
                Assert.True(response.StatusCode == HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync());
            }

            await SaveProfileSection("SavePersonal", new() { ["personal.DateOfBirth"] = "1990-01-01" });
            await SaveProfileSection("SavePersonal", new() { ["personal.DateOfBirth"] = "1990-01-02" });
            await SaveProfileSection("SaveContact", new() { ["contact.PersonalEmail"] = "profile@example.invalid", ["contact.MobileNumber"] = "+60123456789" });
            await SaveProfileSection("SaveContact", new() { ["contact.PersonalEmail"] = "updated@example.invalid", ["contact.MobileNumber"] = "+60123456780" });
            await SaveProfileSection("SaveEmergency", new() { ["emergency.ContactName"] = "First contact", ["emergency.ContactNumber"] = "+60123456781", ["emergency.IsPrimary"] = "true" });
            var firstContactId = await db.EmployeeEmergencyContacts.Where(c => c.EmployeeId == s.Employee && c.IsPrimary).Select(c => c.Id).SingleAsync();
            await SaveProfileSection("SaveEmergency", new() { ["emergency.ContactName"] = "Second contact", ["emergency.ContactNumber"] = "+60123456782", ["emergency.IsPrimary"] = "true" });
            await SaveProfileSection("SaveEmergency", new() { ["emergency.Id"] = firstContactId.ToString(), ["emergency.ContactName"] = "Updated first contact", ["emergency.ContactNumber"] = "+60123456781", ["emergency.IsPrimary"] = "true" });
            Assert.Equal("Updated first contact", await db.EmployeeEmergencyContacts.Where(c => c.EmployeeId == s.Employee && c.IsPrimary).Select(c => c.ContactName).SingleAsync());
            Assert.Contains("Profile 100% complete", await client.GetStringAsync(profile));

            var companyPath = "/Dashboard/hr-manager/module/company?mode=edit&id=" + s.Company;
            var companyPage = await client.GetAsync(companyPath); var companyHtml = await companyPage.Content.ReadAsStringAsync(); Assert.True(companyPage.StatusCode == HttpStatusCode.OK, companyHtml);
            Assert.Contains("Fit entire logo", companyHtml); Assert.Contains("Landscape", companyHtml); Assert.Contains("data-picture-kind=\"company\"", companyHtml);
            var companyUpload = await Upload("company", s.Company, await Version(db, s.Company, true), csrf); Assert.Equal(HttpStatusCode.OK, companyUpload.StatusCode);
            db.Companies.Add(new Company { Id = s.Company + 10, CompanyCode = "QA" + s.Company, CompanyName = "Second authorized QA company", IsActive = true });
            db.UserCompanyAccesses.Add(new UserCompanyAccess { UserId = s.Actor, CompanyId = s.Company + 10 }); await db.SaveChangesAsync();
            var chooser = await client.GetStringAsync("/ChooseCompany"); Assert.Contains("/ProfileImages/", chooser); Assert.DoesNotContain("Foreign image company", chooser);
            // Optional live browser QA is confined to this disposable DB, fictional identities and loopback host. No mail workers.
            var qa = Environment.GetEnvironmentVariable("HRMS_PICTURE_QA");
            if (qa != null && Directory.Exists(qa) && Path.GetFileName(qa).StartsWith("hrms-picture-qa.", StringComparison.Ordinal))
            {
                var colleague = Principal(s.Other, s.Company); await Service(db, colleague).SaveAsync(colleague, "employee", s.OtherEmployee, await Version(db, s.OtherEmployee), PictureFixture.File(), new(), default);
                await File.WriteAllBytesAsync(Path.Combine(qa, "fictional-logo.png"), PictureFixture.Bytes(400, 200));
                await File.WriteAllTextAsync(Path.Combine(qa, "host.txt"), host.Urls.Single() + profile + "\n" + host.Urls.Single() + companyPath + "\n" + host.Urls.Single() + directoryPath);
                var until = DateTimeOffset.UtcNow.AddMinutes(8);
                while (!File.Exists(Path.Combine(qa, "done")) && DateTimeOffset.UtcNow < until) await Task.Delay(500);
            }
        }
        finally { await host.StopAsync(); }
    }
}
