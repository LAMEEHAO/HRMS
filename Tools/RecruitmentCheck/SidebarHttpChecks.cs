using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class SidebarHttpChecks
{
    public static async Task RunAsync(HrmsDbContext db, IConfiguration config, string baseUrl)
    {
        var endpoint = new Uri(baseUrl);
        if (!endpoint.IsLoopback) throw new ArgumentException("Sidebar checks must use a loopback server.");
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o =>
            o.XmlRepository = new SqlDataProtectionKeyRepository(config.GetConnectionString("HRMS")!,
                Path.Combine(Path.GetTempPath(), "no-legacy-sidebar-http-keys")));
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector(
            "Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Cookies", "v2");
        var members = await db.UserRoles.Include(r => r.User).Include(r => r.Role)
            .Where(r => r.User.IsActive && r.User.DeletedAt == null && r.Role.IsActive && r.Role.DeletedAt == null).ToListAsync();
        var moduleIcons = await db.Modules.AsNoTracking()
            .Where(m => (m.ModuleCode == "ASSET_MANAGEMENT" || m.ModuleCode == "RECRUITMENT") && m.DeletedAt == null)
            .ToDictionaryAsync(m => m.ModuleCode, m => m.IconKey);
        if (moduleIcons.GetValueOrDefault("ASSET_MANAGEMENT") != "assets"
            || moduleIcons.GetValueOrDefault("ASSET_MANAGEMENT") == moduleIcons.GetValueOrDefault("RECRUITMENT"))
            throw new Exception("Asset Management and Recruitment must use distinct icon metadata.");
        var count = 0;
        foreach (var member in members)
        {
            if (member.User.MustChangePassword)
            {
                Console.WriteLine($"NOTICE Role {member.Role.RoleCode} account requires password change; security gate retained.");
                continue;
            }
            var companies = await new CompanyContextService(db).GetAllowedAsync(member.UserId);
            foreach (var company in companies)
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, member.UserId.ToString()), new(ClaimTypes.Role, member.Role.RoleCode),
                    new(ClaimTypes.Email, member.User.Email), new("role_name", member.Role.RoleName),
                    SessionStamp.ClaimFor(member.User.PasswordChangedAt)
                };
                if (member.User.EmployeeId.HasValue) claims.Add(new("employee_id", member.User.EmployeeId.Value.ToString()));
                claims.AddRange(CompanyClaims.Build(company, companies.Count > 1));
                var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")),
                    new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10) }, "Cookies");
                using var handler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() };
                handler.CookieContainer.Add(endpoint, new Cookie("HRMS.Auth", new TicketDataFormat(protector).Protect(ticket), "/"));
                using var client = new HttpClient(handler) { BaseAddress = endpoint };
                var (url, html) = await ReadPage(client, endpoint, "/Dashboard");
                var start = html.IndexOf("<aside", StringComparison.Ordinal);
                if (start < 0) throw new Exception("Dashboard sidebar did not render.");
                var end = html.IndexOf("</aside>", start, StringComparison.Ordinal);
                if (start < 0 || end < 0) throw new Exception("Dashboard sidebar did not render.");
                var sidebar = html[start..end];
                var profileSummary = Regex.Match(sidebar, "<details[^>]*class=\"profile-menu sidebar-profile-menu\"[^>]*>\\s*<summary([^>]*)>([\\s\\S]*?)</summary>");
                if (!profileSummary.Success || profileSummary.Value.Contains(WebUtility.HtmlEncode(member.User.Email)))
                    throw new Exception("Sidebar profile email must not appear in the closed header or its tooltip.");
                var profileDropdown = Regex.Match(sidebar, "<div class=\"profile-dropdown\">[\\s\\S]*?</small>").Value;
                if (!profileDropdown.Contains(WebUtility.HtmlEncode(member.User.Email)))
                    throw new Exception("Profile email must remain in the click-to-open dropdown.");
                if (sidebar.Contains("HQ HRMS") || sidebar.Contains("dashboard-brand")
                    || sidebar.IndexOf("sidebar-profile", StringComparison.Ordinal) > sidebar.IndexOf("<nav", StringComparison.Ordinal)
                    || !sidebar.Contains("sidebar-profile-menu") || !sidebar.Contains("sidebar-toggle-expand")
                    || !sidebar.Contains("sidebar-toggle-collapse") || !sidebar.Contains("/Logout")
                    || !sidebar.Contains(WebUtility.HtmlEncode(member.User.Email)))
                    throw new Exception("Sidebar branding, top profile, dropdown, logout or toggle validation failed.");
                if (!html.Contains(WebUtility.HtmlEncode(company.Name))) throw new Exception("Company identity disappeared.");
                var logoutForms = Regex.Matches(html, "<form[^>]*action=\"/Logout\"[\\s\\S]*?</form>");
                if (logoutForms.Count != 1 || Regex.Matches(html, "class=\"[^\"]*profile-menu").Count != 1)
                    throw new Exception("Only the sidebar profile menu and its logout form should remain.");
                var toggle = Regex.Match(sidebar, "<button[^>]*data-sidebar-collapse[\\s\\S]*?</button>").Value;
                if (!toggle.Contains("M8 4v16") || !toggle.Contains("M8 8v8") || toggle.Contains("m16 9") || toggle.Contains("m13 9"))
                    throw new Exception("Sidebar toggle must use the two arrow-free panel states.");
                var slug = url.Split('/', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1)
                    ?? throw new Exception("Role dashboard route missing.");
                var profileLink = Regex.Match(sidebar, "<a[^>]*href=\"([^\"]+)\"[^>]*>My Profile\\s*<span>");
                if (profileLink.Success)
                {
                    if (sidebar.IndexOf("My Profile", StringComparison.Ordinal) < sidebar.IndexOf("My dashboard", StringComparison.Ordinal))
                        throw new Exception("My Profile must appear below My dashboard.");
                    using var profilePage = await client.GetAsync(WebUtility.HtmlDecode(profileLink.Groups[1].Value));
                    if (profilePage.StatusCode != HttpStatusCode.OK)
                        throw new Exception("My Profile shortcut points to an inaccessible section.");
                    Console.WriteLine($"PASS My Profile dropdown link: role {member.Role.RoleCode}, company {company.Code}");
                }
                foreach (var scope in new[] { "company", "global" })
                {
                    var path = $"/Dashboard/{slug}/module/system-parameter-setup?ParameterScope={scope}";
                    using var response = await client.GetAsync(path);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        var parameters = await response.Content.ReadAsStringAsync();
                        if (parameters.Contains("System Name") || parameters.Contains("SYSTEM_NAME") || parameters.Contains("parameter.system_name"))
                            throw new Exception("Retired System Name was displayed in settings.");
                        if (!parameters.Contains("Employee ID Prefix")) throw new Exception("Unrelated system parameters disappeared.");
                        Console.WriteLine($"PASS Parameters {scope}, role {member.Role.RoleCode}, company {company.Code}");
                    }
                    else if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.Found))
                        throw new Exception($"Parameter permissions returned unexpected HTTP {(int)response.StatusCode}.");
                }
                await VerifyModuleCatalogAsync(client, slug, member.RoleId, db);
                await VerifySensitiveDirectoryAsync(client, slug, company.Id, db);
                var token = Regex.Match(logoutForms[0].Value, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                using var logout = await client.PostAsync("/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
                { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token) }));
                if (logout.StatusCode != HttpStatusCode.Found) throw new Exception("Sidebar sign-out failed.");
                using var signedOut = await client.GetAsync("/Dashboard");
                if (signedOut.StatusCode != HttpStatusCode.Found || signedOut.Headers.Location?.ToString().Contains("Login", StringComparison.OrdinalIgnoreCase) != true)
                    throw new Exception("Sidebar sign-out did not clear its isolated test session.");
                Console.WriteLine($"PASS Sidebar/profile/logout/toggle, role {member.Role.RoleCode}, company {company.Code}");
                count++;
            }
        }
        if (count == 0) throw new Exception("No role/company pages were verified.");
        Console.WriteLine($"Verified {count} authorized role/company combinations.");
    }

    private static async Task VerifyModuleCatalogAsync(HttpClient client, string slug, long roleId, HrmsDbContext db)
    {
        var catalogPath = $"/Dashboard/{slug}/module/module-setup";
        using var catalog = await client.GetAsync(catalogPath);
        if (catalog.StatusCode == HttpStatusCode.OK)
        {
            foreach (var status in new[] { "active", "disabled", "archived", "all" })
            {
                using var filtered = await client.GetAsync(catalogPath + "?status=" + status);
                if (filtered.StatusCode != HttpStatusCode.OK) throw new Exception($"Module Setup {status} filter failed.");
                var html = await filtered.Content.ReadAsStringAsync();
                if (!html.Contains("data-ms-status") || !html.Contains("name=\"q\"")
                    || Regex.IsMatch(html, "<button[^>]*>\\s*Delete\\s*</button>"))
                    throw new Exception("Module Setup search/status/archive controls are inconsistent.");
            }
            var recoveryId = await db.Modules.Where(m => m.RouteSlug == "module-setup" && m.DeletedAt == null).Select(m => m.Id).SingleAsync();
            using var recovery = await client.GetAsync(catalogPath + "?selectedId=" + recoveryId);
            var recoveryHtml = await recovery.Content.ReadAsStringAsync();
            if (!recoveryHtml.Contains("required setup page") || recoveryHtml.Contains("handler=Archive"))
                throw new Exception("Required recovery page does not show archive protection.");
            Console.WriteLine("PASS Module Setup filters, archive controls and recovery protection: " + slug);
        }
        else if (catalog.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.Found))
            throw new Exception($"Module Setup returned unexpected HTTP {(int)catalog.StatusCode}.");

        using var access = await client.GetAsync($"/Dashboard/{slug}/module/access-right-setup?groupId={roleId}");
        if (access.StatusCode == HttpStatusCode.OK)
        {
            var html = await access.Content.ReadAsStringAsync();
            var archivedIds = await db.Modules.Where(m => m.DeletedAt != null).Select(m => m.Id).ToListAsync();
            if (archivedIds.Any(id => html.Contains($"data-ar-module-id=\"{id}\"")))
                throw new Exception("Access Right Setup included an archived module.");
            if (!html.Contains("saved permissions are retained"))
                throw new Exception("Access Right Setup lifecycle guidance did not render.");
            Console.WriteLine("PASS Access Right Setup archived-module exclusion: " + slug);
        }
        else if (access.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.Found))
            throw new Exception($"Access Right Setup returned unexpected HTTP {(int)access.StatusCode}.");
    }

    private static async Task<(string Path, string Html)> ReadPage(HttpClient client, Uri endpoint, string path)
    {
        for (var hop = 0; hop < 6; hop++)
        {
            using var response = await client.GetAsync(path);
            if (response.StatusCode == HttpStatusCode.Found)
            {
                var next = new Uri(endpoint, response.Headers.Location ?? throw new Exception("Redirect target missing."));
                if (next.Authority != endpoint.Authority) throw new Exception("Dashboard redirects outside local server.");
                path = next.PathAndQuery;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK) throw new Exception($"Dashboard returned HTTP {(int)response.StatusCode}: {path}");
            return (path, await response.Content.ReadAsStringAsync());
        }
        throw new Exception("Dashboard did not finish redirecting: " + path);
    }

    private static async Task VerifySensitiveDirectoryAsync(HttpClient client, string slug, long companyId, HrmsDbContext db)
    {
        var employeeId = await db.Employees.AsNoTracking().Where(e => e.CompanyId == companyId && e.DeletedAt == null)
            .OrderBy(e => e.Id).Select(e => (long?)e.Id).FirstOrDefaultAsync();
        if (employeeId is null) return;
        var path = $"/Dashboard/{slug}/employee-directory/company?mode=details&id={employeeId}";
        using var response = await client.GetAsync(path);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Found) return;
        if (response.StatusCode != HttpStatusCode.OK) throw new Exception("Employee details failed while checking sensitive controls.");
        if (response.Headers.CacheControl?.NoStore != true) throw new Exception("Employee details response may be cached.");
        var html = await response.Content.ReadAsStringAsync();
        if (html.Contains("data-sensitive-reveal-form"))
        {
            if (!Regex.IsMatch(html, "<button[^>]*data-sensitive-hide[^>]*hidden")
                || !html.Contains("Show sensitive details")) throw new Exception("Sensitive controls did not start masked.");
        }
        // Without an antiforgery token, even an authorized user must not reveal data.
        using var rejected = await client.PostAsync(path + "&handler=RevealSensitive", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = employeeId.ToString()! }));
        if (rejected.StatusCode != HttpStatusCode.BadRequest) throw new Exception("Sensitive reveal bypassed antiforgery validation.");
        Console.WriteLine("PASS Sensitive default controls/no-store/antiforgery: " + slug + ", company " + companyId);
    }
}
