using System.Net;
using System.Security.Claims;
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
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    private sealed class ScopedTheme : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct = default) => Task.FromResult("blue");
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct = default) => Task.FromResult(new SystemThemeState("blue", SystemThemes.DefaultCustomColor));
        public Task SetThemeAsync(string theme, string? color, long? actor, CancellationToken ct = default) => throw new NotSupportedException();
    }
    private sealed class ReadyCompanySchema : ICompanySchemaService { public Task EnsureReadyAsync(CancellationToken ct = default) => Task.CompletedTask; }

    [Fact]
    public async Task Real_Razor_routes_scope_guards_and_CSRF_protect_platform_company_parameter_and_membership_pages()
    {
        var scenario = await SeedAsync();
        string roleCode; long employee; string email;
        await using (var db = fixture.NewScopedContext(scenario.Company))
        {
            roleCode = (await db.Roles.SingleAsync(r => r.Id == scenario.Role)).RoleCode;
            var user = await db.Users.SingleAsync(u => u.Id == scenario.User); employee = user.EmployeeId!.Value; email = user.Email;
            foreach (var code in new[] { "COMPANY_ACCESS_RIGHT_SETUP", "COMPANY_USER_ACCESS_GROUP_SETUP", "COMPANY_COMPANY_ACCESS_SETUP", "SYSTEM_PARAMETER_COMPANY" })
                db.Add(new RoleModulePermission { RoleId = scenario.Role, ModuleId = (await db.Modules.SingleAsync(m => m.ModuleCode == code)).Id,
                    CompanyId = scenario.Company, CanView = true, CanCreate = true, CanEdit = true, CanDelete = true });
            await db.SaveChangesAsync();
        }
        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(CompanyModel).Assembly.GetName().Name,
            ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development",
            Args = ["--hostBuilder:reloadConfigOnChange=false"] });
        builder.Configuration[OnboardingPasswordProvider.ConfigurationKey] = "";
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
        });
        builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(CompanyModel).Assembly);
        builder.Services.AddScoped(sp => fixture.NewScopedContext(http: sp.GetRequiredService<IHttpContextAccessor>()));
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddMemoryCache(); builder.Services.AddSingleton<INavigationCacheSignal, NavigationCacheSignal>();
        builder.Services.Configure<NavigationOptions>(o => { o.DatabaseDriven = true; o.CacheSeconds = 0; });
        builder.Services.AddScoped<INavigationPermissionService, NavigationPermissionService>();
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>();
        builder.Services.AddSingleton<ISystemThemeService, ScopedTheme>();
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>(); builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>();
        builder.Services.AddScoped<ICompanyContextService, CompanyContextService>(); builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<IManageableOnboardingPasswordProvider, DatabaseOnboardingPasswordProvider>();
        builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
        builder.Services.AddScoped<CompanyBrowseAccess>(); builder.Services.AddScoped<CompanyBrowseService>(); builder.Services.AddScoped<ProfileImageService>();
        builder.Services.AddScoped<ICompanySchemaService, ReadyCompanySchema>(); builder.Services.AddScoped<HrSetupWriteService>();
        builder.Services.AddScoped<CompanyAccessInitialization>(); builder.Services.AddScoped<PlatformMembershipService>();
        builder.Services.AddScoped<IAdminLockoutGuard, AdminLockoutGuard>(); builder.Services.AddScoped<SystemAccountGuard>(); builder.Services.AddScoped<UserGroupGrantService>();
        builder.Services.AddScoped<IAccessRightSetupService, AccessRightSetupService>(); builder.Services.AddScoped<IUserAccessGroupService, UserAccessGroupService>();
        await using var host = builder.Build(); host.UseDeveloperExceptionPage(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication();
        host.UseMiddleware<CompanyContextGuardMiddleware>(); host.UseMiddleware<DatabaseNavigationAccessMiddleware>(); host.UseAuthorization(); host.MapRazorPages();
        // Synthetic identity and temporary database only; never included in Program.cs.
        host.MapGet("/_scope-fixture/login", async (HttpContext context) =>
        {
            var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, scenario.User.ToString()), new Claim(ClaimTypes.Role, roleCode),
                new Claim(ClaimTypes.Email, email), new Claim("employee_id", employee.ToString()), new Claim(CompanyClaims.CompanyId, scenario.Company.ToString()) }, CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity)); return Results.Ok();
        });
        await host.StartAsync();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/_scope-fixture/login")).StatusCode);
            var prefix = "/Dashboard/" + RoleDashboardCatalog.ToSlug(roleCode) + "/module/";
            async Task<string> Page(string suffix, string heading)
            {
                var response = await client.GetAsync(prefix + suffix); var html = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.OK, html); Assert.Contains(heading, html); return html;
            }
            await Page("system-parameter-setup?ParameterScope=company", "Company System Parameters");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "system-parameter-setup?ParameterScope=global")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "platform-memberships")).StatusCode);
            var companyEditor = await Page("access-right-setup", "Current company permissions");
            Assert.Matches("<a(?=[^>]*class=\"active\")(?=[^>]*href=\"[^\"]*/module/access-right-setup\")[^>]*>", companyEditor);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "platform-access-rights")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "platform-access-rights?EditorScope=company")).StatusCode);
            await Page("user-access-group-setup", "User Access Group Setup");
            await Page("company-access-setup", "Company Access Setup");
            await using (var db = fixture.NewScopedContext(scenario.Company))
            {
                var platform = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
                db.Add(new PlatformUserRole { UserId = scenario.User, RoleId = platform.Id, ValidFrom = Today.AddDays(-1) }); await db.SaveChangesAsync();
            }
            await Page("system-parameter-setup?ParameterScope=global", "Global System Parameters");
            var legacyPlatform = await client.GetAsync(prefix + "access-right-setup?EditorScope=platform");
            Assert.Equal(HttpStatusCode.Redirect, legacyPlatform.StatusCode);
            Assert.Equal(prefix + "platform-access-rights", legacyPlatform.Headers.Location?.OriginalString);
            var platformEditor = await Page("platform-access-rights?groupId=" + scenario.Role, "Platform permissions");
            Assert.Contains("<title>Platform Access Rights", platformEditor);
            Assert.Matches("<a(?=[^>]*class=\"active\")(?=[^>]*href=\"[^\"]*/module/platform-access-rights\")[^>]*>", platformEditor);
            Assert.DoesNotMatch("<a(?=[^>]*class=\"active\")(?=[^>]*href=\"[^\"]*/module/access-right-setup\")[^>]*>", platformEditor);
            Assert.Contains("href=\"" + prefix + "platform-access-rights?groupId=", platformEditor);
            Assert.Contains("action=\"" + prefix + "platform-access-rights?handler=Save\"", platformEditor);
            Assert.Contains("action=\"" + prefix + "platform-access-rights?handler=CopyFrom\"", platformEditor);
            await Page("platform-access-rights?EditorScope=company", "Platform permissions");
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(prefix + "platform-access-rights?handler=Save",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["EditorScope"] = "platform", ["groupId"] = scenario.Role.ToString() }))).StatusCode);
            var platformCsrf = WebUtility.HtmlDecode(Regex.Match(platformEditor, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(platformCsrf);
            // An invalid group makes this a non-mutating POST while still verifying
            // that PRG navigation stays on the platform endpoint for both handlers.
            foreach (var handler in new[] { "Save", "CopyFrom" })
            {
                var posted = await client.PostAsync(prefix + "platform-access-rights?handler=" + handler,
                    new FormUrlEncodedContent(new Dictionary<string, string> { ["EditorScope"] = "company", ["groupId"] = "-1", ["sourceGroupId"] = "-1", ["__RequestVerificationToken"] = platformCsrf }));
                Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
                Assert.StartsWith(prefix + "platform-access-rights?", posted.Headers.Location?.OriginalString);
            }
            await Page("company?mode=add", "Start empty");
            var membership = await Page("platform-memberships", "Add or update a platform membership");
            var csrf = WebUtility.HtmlDecode(Regex.Match(membership, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(csrf);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(prefix + "platform-memberships?handler=Remove", new FormUrlEncodedContent(new Dictionary<string, string> { ["userId"] = scenario.User.ToString(), ["groupId"] = scenario.Role.ToString() }))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "access-right-setup?EditorScope=invalid")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "system-parameter-setup?ParameterScope=invalid")).StatusCode);
            await using (var db = fixture.NewScopedContext(scenario.Company))
            {
                var globalParameter = await db.Modules.SingleAsync(m => m.ModuleCode == "SYSTEM_PARAMETER_GLOBAL");
                db.Add(new RoleModulePermission { RoleId = scenario.Role, ModuleId = globalParameter.Id, CanView = true, CanEdit = true });
                db.Add(new PlatformUserRole { UserId = scenario.User, RoleId = scenario.Role, ValidFrom = Today.AddDays(-1) });
                var developer = await db.PlatformUserRoles.SingleAsync(r => r.UserId == scenario.User && r.Role.RoleCode == "SYSTEM_DEVELOPER");
                db.Remove(developer); await db.SaveChangesAsync();
            }
            var limitedGlobal = await Page("system-parameter-setup?ParameterScope=global", "Global System Parameters");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(prefix + "platform-access-rights")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(prefix + "platform-access-rights?handler=Save",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["EditorScope"] = "company", ["groupId"] = "-1", ["__RequestVerificationToken"] = platformCsrf }))).StatusCode);
            Assert.DoesNotContain("mode=edit-default-password", limitedGlobal);
            // Viewing the page initializes the existing provider's empty setting.
            // A denied change must preserve that entire row, not assume it is absent.
            string passwordSettingBefore;
            await using (var db = fixture.NewScopedContext(scenario.Company))
                passwordSettingBefore = System.Text.Json.JsonSerializer.Serialize(await db.SystemSettings.AsNoTracking()
                    .SingleAsync(s => s.SettingKey == DatabaseOnboardingPasswordProvider.SettingKey));
            var forbiddenPassword = await client.PostAsync(prefix + "system-parameter-setup?handler=SaveDefaultPassword&ParameterScope=company",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["ParameterScope"] = "global", ["__RequestVerificationToken"] = csrf }));
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenPassword.StatusCode);
            await using (var db = fixture.NewScopedContext(scenario.Company))
            {
                Assert.Equal(passwordSettingBefore, System.Text.Json.JsonSerializer.Serialize(await db.SystemSettings.AsNoTracking()
                    .SingleAsync(s => s.SettingKey == DatabaseOnboardingPasswordProvider.SettingKey)));
                db.Add(new PlatformUserRole { UserId = scenario.User, RoleId = (await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER")).Id, ValidFrom = Today.AddDays(-1) });
                await db.SaveChangesAsync();
            }
            if (Environment.GetEnvironmentVariable("HRMS_COMPANY_SCOPE_BROWSER_HOLD") == "1")
            {
                var seconds = int.TryParse(Environment.GetEnvironmentVariable("HRMS_COMPANY_SCOPE_BROWSER_SECONDS"), out var requested) ? Math.Clamp(requested, 30, 600) : 300;
                Console.WriteLine("SCOPED_QA_URL=" + host.Urls.Single() + "/_scope-fixture/login");
                Console.WriteLine("SCOPED_QA_PREFIX=" + host.Urls.Single() + prefix);
                // The console runner buffers test output until completion. Expose
                // only the fictional loopback fixture's address for optional UI QA.
                await File.WriteAllLinesAsync(Path.Combine(Path.GetTempPath(), "hrms-company-scope-qa-address.txt"),
                    [host.Urls.Single() + "/_scope-fixture/login", host.Urls.Single() + prefix]);
                await Task.Delay(TimeSpan.FromSeconds(seconds));
            }
        }
        finally { await host.StopAsync(); }
    }
}
