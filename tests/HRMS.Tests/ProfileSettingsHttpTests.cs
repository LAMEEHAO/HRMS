using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Models;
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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class ProfileImageTests
{
    private const string SettingsPath = "/Dashboard/hr-manager/profile-settings";
    private const string OldSettingsPassword = "Fictional-Old!Pass123";
    private const string NewSettingsPassword = "Fictional-New!Pass456";
    private const string DefaultSettingsPassword = "Fictional-Default!123";
    private async Task<WebApplication> SettingsHost(Scenario s, NotificationTests.TestNavigation navigation)
    {
        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(ProfileSettingsModel).Assembly.GetName().Name, ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot"), EnvironmentName = "Development" });
        builder.Logging.ClearProviders(); builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => { o.LoginPath = "/Login"; o.AccessDeniedPath = "/Denied"; o.Events.OnValidatePrincipal = SessionStamp.ValidateAsync; });
        var translationCatalog = new HrmsLogin.Services.Localization.TranslationCatalog(Path.Combine(root, "Resources", "i18n"));
        HrmsLogin.Services.Localization.Loc.Initialize(translationCatalog);
        builder.Services.AddSingleton(translationCatalog);
        builder.Services.AddSingleton<Microsoft.Extensions.Localization.IStringLocalizerFactory, HrmsLogin.Services.Localization.JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(Microsoft.Extensions.Localization.IStringLocalizer<>), typeof(Microsoft.Extensions.Localization.StringLocalizer<>));
        builder.Services.AddTransient<Microsoft.Extensions.Localization.IStringLocalizer>(sp => sp.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<HrmsLogin.Services.Localization.UserLanguagePreferenceService>();
        builder.Services.AddAuthorization(); builder.Services.AddHttpContextAccessor(); builder.Services.AddRazorPages().AddApplicationPart(typeof(ProfileSettingsModel).Assembly);
        builder.Services.AddScoped(_ => fixture.NewContext()); builder.Services.AddSingleton<IDataProtectionProvider>(Keys);
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>(); builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>(); builder.Services.AddSingleton<ISystemThemeService, PictureTheme>();
        builder.Services.AddSingleton<INavigationPermissionService>(navigation); builder.Services.AddScoped<ICompanyContextService, CompanyContextService>(); builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>(); builder.Services.AddScoped<ISystemParameterService, SystemParameterService>(); builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
        builder.Services.AddScoped<ProfileImageService>(); builder.Services.AddScoped<ProfileDisplayNameService>(); builder.Services.AddScoped<PasswordChangeService>();
        builder.Services.AddSingleton<IPasswordHasher<UserAccount>>(SqlServerFixture.Hasher);
        builder.Services.Configure<HrmsLogin.Options.AuthenticationOptions>(o => o.MaximumFailedAttempts = 3);
        builder.Services.AddScoped(sp => PersonalDataProtector.CreateForStandaloneVerifier(Keys, sp.GetRequiredService<IWebHostEnvironment>()));
        var host = builder.Build(); host.UseDeveloperExceptionPage(); host.UseStaticFiles(); host.UseRouting(); host.UseAuthentication(); host.UseMiddleware<MustChangePasswordMiddleware>(); host.UseAuthorization(); host.UseMiddleware<DatabaseNavigationAccessMiddleware>(); host.MapRazorPages();
        // Test-host-only sign-in for fixed fictional identities. Never registered in Program or a real HRMS host.
        host.MapGet("/_settings-fixture/sign-in", async (HttpContext http, HrmsLogin.Data.HrmsDbContext db) =>
        {
            var account = await db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Actor);
            var identity = new ClaimsIdentity(Principal(s.Actor, s.Company).Claims, CookieAuthenticationDefaults.AuthenticationScheme);
            identity.AddClaim(new Claim("employee_id", s.Employee.ToString())); identity.AddClaim(new Claim("fixture_custom", "retained")); identity.AddClaim(SessionStamp.ClaimFor(account.PasswordChangedAt));
            var properties = new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(45), AllowRefresh = true };
            properties.Items[SessionStamp.SessionTimeoutItemKey] = "45";
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), properties); return Results.Ok();
        });
        host.MapGet("/_settings-fixture/session", async (HttpContext http) =>
        {
            var ticket = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Json(new { role = http.User.FindFirstValue(ClaimTypes.Role), employee = http.User.FindFirstValue("employee_id"), company = http.User.GetCompanyId(), custom = http.User.FindFirstValue("fixture_custom"), expires = ticket.Properties?.ExpiresUtc, stamp = http.User.FindFirstValue(SessionStamp.ClaimType) });
        }).RequireAuthorization();
        await host.StartAsync(); return host;
    }
    private static HttpClient SettingsClient(WebApplication host) => new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(host.Urls.Single()) };
    private static async Task<string> SettingsToken(HttpClient client)
    {
        var response = await client.GetAsync(SettingsPath); var html = await response.Content.ReadAsStringAsync(); Assert.True(response.StatusCode == HttpStatusCode.OK, html);
        var token = WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value); Assert.NotEmpty(token); return token;
    }
    private static Task<HttpResponseMessage> PasswordPost(HttpClient client, string? token, string current, string next, string confirm, string path = SettingsPath + "?handler=ChangePassword")
    {
        var values = new Dictionary<string, string> { ["currentPassword"] = current, ["newPassword"] = next, ["confirmPassword"] = confirm, ["userId"] = "999999", ["employeeId"] = "999999", ["role"] = "SUPER_ADMIN" };
        if (token != null) values["__RequestVerificationToken"] = token;
        return client.PostAsync(path, new FormUrlEncodedContent(values));
    }
    private async Task SetSettingsPassword(HrmsLogin.Data.HrmsDbContext db, Scenario s)
    {
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Actor); var hash = SqlServerFixture.Hasher.HashPassword(user, OldSettingsPassword);
        await db.Users.Where(u => u.Id == s.Actor).ExecuteUpdateAsync(u => u.SetProperty(x => x.PasswordHash, hash).SetProperty(x => x.PasswordChangedAt, DateTimeOffset.UtcNow.AddDays(-2)).SetProperty(x => x.MustChangePassword, false)); db.ChangeTracker.Clear();
    }
    [Fact]
    public async Task Settings_password_change_reuses_policy_preserves_this_cookie_and_revokes_other_sessions_without_changing_identity()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); await SetSettingsPassword(db, s); var nav = new NotificationTests.TestNavigation { Edit = false };
        await using var host = await SettingsHost(s, nav); using var client = SettingsClient(host); using var oldSession = SettingsClient(host); using var anonymous = SettingsClient(host);
        Assert.Equal(HttpStatusCode.Redirect, (await anonymous.GetAsync(SettingsPath)).StatusCode);
        await client.GetAsync("/_settings-fixture/sign-in"); await oldSession.GetAsync("/_settings-fixture/sign-in"); var token = await SettingsToken(client);
        // Optional visual QA: fixed fictional staff, disposable DB, loopback only, no background workers.
        var qa = Environment.GetEnvironmentVariable("HRMS_SETTINGS_QA");
        if (qa != null && Directory.Exists(qa) && Path.GetFileName(qa).StartsWith("hrms-settings-qa.", StringComparison.Ordinal))
        {
            await File.WriteAllTextAsync(Path.Combine(qa, "host.txt"), host.Urls.Single());
            var until = DateTimeOffset.UtcNow.AddMinutes(8);
            while (!File.Exists(Path.Combine(qa, "done")) && DateTimeOffset.UtcNow < until) await Task.Delay(500);
        }
        var before = await db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Actor); var otherHash = await db.Users.Where(u => u.Id == s.Other).Select(u => u.PasswordHash).SingleAsync(); var employeeName = await db.Employees.Where(e => e.Id == s.Employee).Select(e => e.FullName).SingleAsync();
        var sessionBefore = JsonDocument.Parse(await client.GetStringAsync("/_settings-fixture/session")).RootElement.Clone();
        Assert.Equal(HttpStatusCode.BadRequest, (await PasswordPost(client, null, OldSettingsPassword, NewSettingsPassword, NewSettingsPassword)).StatusCode);
        foreach (var values in new[] { ("", NewSettingsPassword, NewSettingsPassword, "Enter your current password"), (OldSettingsPassword, "weak", "weak", PasswordPolicy.Message), (OldSettingsPassword, NewSettingsPassword, "Mismatch!Password123", PasswordChangeService.MismatchMessage), (OldSettingsPassword, OldSettingsPassword, OldSettingsPassword, PasswordChangeService.SameAsCurrentMessage) })
        {
            var response = await PasswordPost(client, token, values.Item1, values.Item2, values.Item3); var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()); Assert.True(response.StatusCode == HttpStatusCode.OK, html); Assert.Contains(values.Item4, html);
            Assert.DoesNotContain(OldSettingsPassword, html); Assert.DoesNotContain(NewSettingsPassword, html); Assert.Equal(before.PasswordHash, await db.Users.Where(u => u.Id == s.Actor).Select(u => u.PasswordHash).SingleAsync());
        }
        var wrong = await PasswordPost(client, token, "Wrong-Current!Pass123", NewSettingsPassword, NewSettingsPassword); Assert.Contains(PasswordChangeService.WrongCurrentMessage, await wrong.Content.ReadAsStringAsync()); Assert.Equal(1, await db.Users.Where(u => u.Id == s.Actor).Select(u => u.FailedLoginAttempts).SingleAsync());
        var changed = await PasswordPost(client, token, OldSettingsPassword, NewSettingsPassword, NewSettingsPassword); Assert.Equal(HttpStatusCode.Redirect, changed.StatusCode); Assert.Contains("profile-settings", changed.Headers.Location!.ToString());
        var after = await db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Actor); Assert.NotEqual(before.PasswordHash, after.PasswordHash); Assert.NotEqual(before.PasswordChangedAt, after.PasswordChangedAt); Assert.False(after.MustChangePassword); Assert.Equal(0, after.FailedLoginAttempts);
        Assert.Equal(before.Email, after.Email); Assert.Equal(before.EmployeeId, after.EmployeeId); Assert.Equal(before.DisplayName, after.DisplayName); Assert.Equal(otherHash, await db.Users.Where(u => u.Id == s.Other).Select(u => u.PasswordHash).SingleAsync()); Assert.Equal(employeeName, await db.Employees.Where(e => e.Id == s.Employee).Select(e => e.FullName).SingleAsync());
        var sessionAfter = JsonDocument.Parse(await client.GetStringAsync("/_settings-fixture/session")).RootElement;
        foreach (var field in new[] { "role", "employee", "company", "custom", "expires" }) Assert.Equal(sessionBefore.GetProperty(field).ToString(), sessionAfter.GetProperty(field).ToString()); Assert.Equal(SessionStamp.ValueFor(after.PasswordChangedAt), sessionAfter.GetProperty("stamp").GetString());
        Assert.Equal(HttpStatusCode.Redirect, (await oldSession.GetAsync(SettingsPath)).StatusCode); Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(SettingsPath)).StatusCode);
        var audit = await db.AuditLogs.SingleAsync(a => a.UserId == s.Actor && a.ActionDescription == "Password changed by the account holder."); Assert.Equal(s.Actor, audit.EntityId); Assert.DoesNotContain(OldSettingsPassword, audit.MetadataJson); Assert.DoesNotContain(NewSettingsPassword, audit.MetadataJson); Assert.DoesNotContain(after.PasswordHash, audit.MetadataJson);
        var auth = new HrmsLogin.Services.AuthenticationService(db, SqlServerFixture.Hasher, Options.Create(new HrmsLogin.Options.AuthenticationOptions())); Assert.False((await auth.AuthenticateAsync(before.Email, OldSettingsPassword, null, default)).Succeeded); db.ChangeTracker.Clear(); Assert.True((await auth.AuthenticateAsync(before.Email, NewSettingsPassword, null, default)).Succeeded);
        await host.StopAsync();
    }
    [Fact]
    public async Task Settings_lockout_permissions_unlinked_and_forced_change_cannot_be_bypassed()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); await SetSettingsPassword(db, s); var nav = new NotificationTests.TestNavigation { OnlyModule = "my-contact-information", Edit = false };
        await using var host = await SettingsHost(s, nav); using var client = SettingsClient(host); await client.GetAsync("/_settings-fixture/sign-in"); var token = await SettingsToken(client);
        var settings = await client.GetStringAsync(SettingsPath); Assert.Contains("section=contact", settings); Assert.DoesNotContain("name=\"userId\"", settings);
        nav.Allowed = false; var denied = await PasswordPost(client, token, OldSettingsPassword, NewSettingsPassword, NewSettingsPassword); Assert.Equal(HttpStatusCode.Redirect, denied.StatusCode); Assert.Equal("/Denied", new Uri(client.BaseAddress!, denied.Headers.Location!).AbsolutePath); nav.Allowed = true;
        Assert.Equal(HttpStatusCode.Redirect, (await PasswordPost(client, token, OldSettingsPassword, NewSettingsPassword, NewSettingsPassword, "/Dashboard/employee/profile-settings?handler=ChangePassword")).StatusCode);
        await db.Users.Where(u => u.Id == s.Actor).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmployeeId, (long?)null)); var unlinked = await client.GetAsync(SettingsPath); Assert.Equal("/Denied", new Uri(client.BaseAddress!, unlinked.Headers.Location!).AbsolutePath); await db.Users.Where(u => u.Id == s.Actor).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmployeeId, (long?)s.Employee));
        await db.Users.Where(u => u.Id == s.Actor).ExecuteUpdateAsync(u => u.SetProperty(x => x.MustChangePassword, true)); var forced = await client.GetAsync(SettingsPath); Assert.StartsWith("/ChangePassword", forced.Headers.Location!.ToString()); Assert.Equal(HttpStatusCode.Forbidden, (await PasswordPost(client, token, OldSettingsPassword, NewSettingsPassword, NewSettingsPassword)).StatusCode);
        var forcePage = await client.GetStringAsync("/ChangePassword"); Assert.Contains("Choose your own password", forcePage); var forceToken = WebUtility.HtmlDecode(Regex.Match(forcePage, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
        var forcedSave = await client.PostAsync("/ChangePassword", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = forceToken, ["CurrentPassword"] = OldSettingsPassword, ["NewPassword"] = NewSettingsPassword, ["ConfirmPassword"] = NewSettingsPassword })); Assert.Equal(HttpStatusCode.Redirect, forcedSave.StatusCode); Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(SettingsPath)).StatusCode);
        token = await SettingsToken(client);
        for (var i = 0; i < 3; i++) await PasswordPost(client, token, "Wrong-Current!Pass123", OldSettingsPassword, OldSettingsPassword);
        var locked = await db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Actor); Assert.NotNull(locked.LockedAt); Assert.Equal(3, locked.FailedLoginAttempts); Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(SettingsPath)).StatusCode);
        Assert.Equal(PasswordVerificationResult.Success, SqlServerFixture.Hasher.VerifyHashedPassword(locked, locked.PasswordHash, NewSettingsPassword));
        await host.StopAsync();
    }
}
