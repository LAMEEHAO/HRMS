using System.Net;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class CompanyBrowseTests
{
    private sealed class Theme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme, string? color, long? actor, CancellationToken ct = default) => throw new NotSupportedException();
    }
    private sealed class ReadySchema : ICompanySchemaService { public Task EnsureReadyAsync(CancellationToken ct = default) => Task.CompletedTask; }
    private async Task<WebApplication> Host(Scenario s)
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(MyCompaniesModel).Assembly.GetName().Name, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
        });
        builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor(); builder.Services.AddTestLocalization();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(MyCompaniesModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext()); builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddMemoryCache(); builder.Services.AddSingleton<INavigationCacheSignal, NavigationCacheSignal>();
        builder.Services.Configure<NavigationOptions>(o => { o.DatabaseDriven = true; o.CacheSeconds = 60; o.BypassRoleCodes = []; });
        builder.Services.AddScoped<INavigationPermissionService, NavigationPermissionService>();
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>(); builder.Services.AddSingleton<ISystemThemeService, Theme>();
        builder.Services.AddScoped<ICompanyContextService, CompanyContextService>(); builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
        builder.Services.AddScoped<CompanyBrowseAccess>(); builder.Services.AddScoped<CompanyBrowseService>(); builder.Services.AddScoped<ProfileImageService>();
        builder.Services.AddScoped<ICompanySchemaService, ReadySchema>(); builder.Services.AddScoped<HrSetupWriteService>();
        var host = builder.Build(); host.UseDeveloperExceptionPage(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication();
        host.UseMiddleware<CompanyContextGuardMiddleware>(); host.UseMiddleware<DatabaseNavigationAccessMiddleware>(); host.UseAuthorization(); host.MapRazorPages();
        // Fixed fictional actors only; these endpoints exist solely in this disposable loopback host.
        host.MapGet("/_company-fixture/login/{viewer:bool}", async (HttpContext context, bool viewer) =>
        { await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(s, viewer)); return Results.Ok(); });
        host.MapGet("/_company-fixture/company", (HttpContext context) => Results.Text(context.User.GetCompanyId()?.ToString() ?? "none")).RequireAuthorization();
        await host.StartAsync(); return host;
    }
    private static HttpClient Client(WebApplication host) => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };

    [Fact]
    public async Task Real_pages_enforce_directory_grants_limit_metadata_and_reuse_CSRF_protected_assignment_checked_switching()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db);
        // Preserve an actual scoped Company management route to prove discovery does not unlock it.
        if (!db.Modules.Any(m => m.ModuleCode == "COMPANY"))
        {
            db.Add(new Module { ModuleCode = "COMPANY", ModuleName = "Company", RouteSlug = "company", ModuleType = "PAGE", WorkspaceScope = "SYSTEM", DataScope = "ORGANIZATION", IsActive = true, SupportsCreate = true, SupportsEdit = true });
            await db.SaveChangesAsync();
        }
        await using var host = await Host(s); using var viewer = Client(host); using var admin = Client(host); using var anon = Client(host);
        try
        {
            const string directory = "/Dashboard/super-admin/company-directory"; const string mine = "/Dashboard/super-admin/my-companies";
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(directory)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(mine)).StatusCode);
            await viewer.GetAsync("/_company-fixture/login/true"); await admin.GetAsync("/_company-fixture/login/false");
            var qa = Environment.GetEnvironmentVariable("HRMS_COMPANY_QA");
            if (qa != null && Directory.Exists(qa) && Path.GetFileName(qa).StartsWith("hrms-company-qa.", StringComparison.Ordinal))
            {
                await File.WriteAllTextAsync(Path.Combine(qa, "host.txt"), host.Urls.Single());
                var until = DateTimeOffset.UtcNow.AddMinutes(5);
                while (!File.Exists(Path.Combine(qa, "done")) && DateTimeOffset.UtcNow < until) await Task.Delay(500);
            }
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(directory)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(mine)).StatusCode);
            var adminChoice = await admin.GetAsync("/ChooseCompany");
            Assert.Equal(HttpStatusCode.OK, adminChoice.StatusCode); // single-company users still see the selector
            Assert.Contains("company-choice-list", await adminChoice.Content.ReadAsStringAsync());
            var response = await viewer.GetAsync(directory + "?Search=" + s.Prefix); var html = await response.Content.ReadAsStringAsync(); Assert.True(response.StatusCode == HttpStatusCode.OK, html);
            Assert.Contains(s.Other.CompanyName, html); Assert.Contains("Not assigned", html); Assert.Contains("Inactive", html);
            Assert.DoesNotContain("never-expose-contact", html); Assert.DoesNotContain("NEVER_EXPOSE_REGISTRATION", html); Assert.DoesNotContain(s.Prefix + " Deleted", html);
            Assert.Contains("company-browse-grid", html); Assert.DoesNotContain("/ChooseCompany?handler=Switch", html);
            Assert.Contains("company-browse-input-wrap", html); Assert.Contains("name=\"Status\"", html);
            Assert.DoesNotContain("Open workspace", html); Assert.DoesNotContain("Open dashboard", html);
            Assert.Contains("Current company", html); Assert.Contains("Access assigned", html);
            var styles = await viewer.GetStringAsync("/css/company-browse.css");
            Assert.Contains("background:var(--dash-blue-dark", styles); Assert.Contains("appearance:none", styles);
            Assert.Contains(".company-browse-filters .dashboard-input:focus", styles);
            Assert.Contains("__RequestVerificationToken", html);
            var otherCard = Regex.Match(html, "<article[^>]*>[\\s\\S]*?" + Regex.Escape(s.Other.CompanyName) + "[\\s\\S]*?</article>").Value;
            Assert.DoesNotContain($"value=\"{s.Other.Id}\"", otherCard);
            var mineResponse = await viewer.GetAsync(mine); var mineHtml = await mineResponse.Content.ReadAsStringAsync(); Assert.True(mineResponse.StatusCode == HttpStatusCode.OK, mineHtml);
            Assert.Contains(s.Home.CompanyName, mineHtml); Assert.Contains(s.Assigned.CompanyName, mineHtml); Assert.DoesNotContain(s.Other.CompanyName, mineHtml);
            Assert.Contains("Add company", mineHtml); Assert.Contains("mode=edit", mineHtml); Assert.Contains("Company details", mineHtml);
            Assert.Contains("company-browse-tabs", mineHtml);
            Assert.DoesNotContain("Open workspace", mineHtml); Assert.DoesNotContain("Open dashboard", mineHtml);
            Assert.DoesNotContain("<span>Switch company</span>", mineHtml);
            Assert.Matches("class=\"company-context-chip interactive\"[^>]*href=\"/ChooseCompany", mineHtml);
            Assert.DoesNotContain("data-nav-search=\"System Setup Company Full\"", mineHtml);
            var details = await viewer.GetAsync($"/Dashboard/super-admin/module/company?mode=details&id={s.Home.Id}");
            Assert.Equal(HttpStatusCode.OK, details.StatusCode);
            var editor = await viewer.GetAsync($"/Dashboard/super-admin/module/company?mode=edit&id={s.Assigned.Id}");
            Assert.Equal(HttpStatusCode.OK, editor.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/Dashboard/super-admin/module/company?mode=add")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/Dashboard/super-admin/module/company?mode=details&id={s.Other.Id}")).StatusCode);
            // Switch only through the real selector reached from the header, not company cards.
            var chooserUrl = WebUtility.HtmlDecode(Regex.Match(mineHtml, "class=\"company-context-chip interactive\"[^>]*href=\"([^\"]+)\"").Groups[1].Value);
            var choiceHtml = await viewer.GetStringAsync(chooserUrl);
            Assert.Contains("company-choice-list", choiceHtml);
            var token = WebUtility.HtmlDecode(Regex.Match(choiceHtml, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value); Assert.NotEmpty(token);
            var switchAction = WebUtility.HtmlDecode(Regex.Match(choiceHtml, "action=\"([^\"]*handler=Switch[^\"]*)\"").Groups[1].Value); Assert.NotEmpty(switchAction);
            var before = await db.UserCompanyAccesses.CountAsync();
            Task<HttpResponseMessage> Switch(long id, string? csrf) { var fields = new Dictionary<string, string> { ["companyId"] = id.ToString() }; if (csrf != null) fields["__RequestVerificationToken"] = csrf; return viewer.PostAsync(switchAction, new FormUrlEncodedContent(fields)); }
            Assert.Equal(HttpStatusCode.BadRequest, (await Switch(s.Assigned.Id, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Switch(s.Other.Id, token)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await Switch(s.Inactive.Id, token)).StatusCode);
            Assert.Equal(s.Home.Id.ToString(), await viewer.GetStringAsync("/_company-fixture/company"));
            var switched = await Switch(s.Assigned.Id, token); Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode); Assert.Equal("/Dashboard/super-admin", switched.Headers.Location!.ToString());
            Assert.Equal(s.Assigned.Id.ToString(), await viewer.GetStringAsync("/_company-fixture/company"));
            Assert.Equal(before, await db.UserCompanyAccesses.CountAsync());
            Assert.Contains(await db.AuditLogs.Where(a => a.UserId == s.Viewer.Id).ToListAsync(), a => a.EntityType == "CompanySwitch");
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await viewer.PostAsync(directory, new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token }))).StatusCode);
            var editHtml = await editor.Content.ReadAsStringAsync();
            var version = WebUtility.HtmlDecode(Regex.Match(editHtml, "name=\"Input.RowVersion\"[^>]*value=\"([^\"]+)\"").Groups[1].Value); Assert.NotEmpty(version);
            var updatedName = s.Assigned.CompanyName + " refined";
            var saved = await viewer.PostAsync("/Dashboard/super-admin/module/company?handler=Save", new FormUrlEncodedContent(new Dictionary<string,string> {
                ["__RequestVerificationToken"] = token, ["Input.Id"] = s.Assigned.Id.ToString(), ["Input.RowVersion"] = version,
                ["Input.CompanyCode"] = s.Assigned.CompanyCode, ["Input.CompanyName"] = updatedName, ["Input.RegistrationNumber"] = "TEST-ONLY",
                ["Input.CompanyType"] = "Private", ["Input.Address"] = "Fictional address", ["Input.Country"] = "Malaysia", ["Input.State"] = "Selangor",
                ["Input.Phone"] = "+60123456789", ["Input.Email"] = "company@example.invalid", ["Input.IsActive"] = "true" }));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode); Assert.Equal(mine, saved.Headers.Location!.ToString());
            var afterSave = await viewer.GetStringAsync(mine); Assert.Contains(updatedName + " was updated successfully.", afterSave);
            Assert.Equal(updatedName, await db.Companies.Where(c => c.Id == s.Assigned.Id).Select(c => c.CompanyName).SingleAsync());
            // An ordinary Directory viewer still gets My Companies, but not Company management.
            await db.UserRoles.Where(r => r.UserId == s.Viewer.Id && r.Role.RoleCode == "SUPER_ADMIN").ExecuteDeleteAsync();
            var readOnly = await viewer.GetAsync(mine); var readOnlyHtml = await readOnly.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, readOnly.StatusCode);
            Assert.DoesNotContain("Add company", readOnlyHtml); Assert.DoesNotContain("Company details", readOnlyHtml); Assert.DoesNotContain("mode=edit", readOnlyHtml);
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"/Dashboard/super-admin/module/company?mode=edit&id={s.Home.Id}")).StatusCode);
        }
        finally { await host.StopAsync(); }
    }
}
