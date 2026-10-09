using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class NotificationHttpChecks
{
    // Loopback only, read-only business data. Uses existing accounts' test cookies;
    // never submits approvals, preference changes, messages or payroll operations.
    public static async Task RunAsync(HrmsDbContext db, IConfiguration config, string baseUrl)
    {
        var endpoint = new Uri(baseUrl); if (!endpoint.IsLoopback) throw new ArgumentException("Use a loopback QA server.");
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o => o.XmlRepository =
            new SqlDataProtectionKeyRepository(config.GetConnectionString("HRMS")!, Path.Combine(Path.GetTempPath(), "notification-check-keys")));
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Cookies", "v2");
        var members = await db.UserRoles.Include(x => x.User).Include(x => x.Role).Where(x => x.User.IsActive && x.User.DeletedAt == null && !x.User.MustChangePassword && x.Role.IsActive && x.Role.DeletedAt == null).ToListAsync();
        var checkedCount = 0;
        foreach (var member in members.GroupBy(x => x.RoleId).Select(g => g.First()))
        {
            var companies = await new CompanyContextService(db).GetAllowedAsync(member.UserId);
            foreach (var company in companies)
            {
                var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, member.UserId.ToString()), new(ClaimTypes.Role, member.Role.RoleCode), new(ClaimTypes.Email, member.User.Email), new("role_name", member.Role.RoleName), SessionStamp.ClaimFor(member.User.PasswordChangedAt) };
                if (member.User.EmployeeId.HasValue) claims.Add(new("employee_id", member.User.EmployeeId.Value.ToString()));
                claims.AddRange(CompanyClaims.Build(company, companies.Count > 1));
                var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")), new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(15) }, "Cookies");
                using var handler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() };
                handler.CookieContainer.Add(endpoint, new Cookie("HRMS.Auth", new TicketDataFormat(protector).Protect(ticket), "/"));
                using var client = new HttpClient(handler) { BaseAddress = endpoint };
                string path = "/Dashboard/notifications"; string html = "";
                for (var n = 0; n < 4; n++)
                {
                    using var response = await client.GetAsync(path);
                    if (response.StatusCode == HttpStatusCode.Found) { path = response.Headers.Location!.ToString(); continue; }
                    if (response.StatusCode != HttpStatusCode.OK) throw new Exception("Notification centre did not render: " + response.StatusCode);
                    html = await response.Content.ReadAsStringAsync(); break;
                }
                if (!html.Contains("data-notification-centre") || !html.Contains("signalr.min.js") || html.Contains("notification-dot\">3")) throw new Exception("Live bell/centre markup is missing or hard-coded.");
                var route = WebUtility.HtmlDecode(Regex.Match(html, "data-notification-url=\"([^\"]+)\"").Groups[1].Value);
                var token = WebUtility.HtmlDecode(Regex.Match(html, "data-token=\"([^\"]+)\"").Groups[1].Value);
                using var inboxResponse = await client.GetAsync(route + "?handler=Inbox&companyId=999999&userId=999999");
                if (inboxResponse.StatusCode != HttpStatusCode.OK) throw new Exception("Inbox JSON failed.");
                using var inbox = JsonDocument.Parse(await inboxResponse.Content.ReadAsStringAsync());
                if (!inbox.RootElement.TryGetProperty("unreadCount", out _)) throw new Exception("Real unread count is missing.");
                using var open = await client.GetAsync(route + "?handler=Open&id=9223372036854775807");
                if (open.StatusCode != HttpStatusCode.NotFound) throw new Exception("Foreign/missing notification was not denied.");
                using var invalidRead = await client.PostAsync(route + "?handler=Read", new FormUrlEncodedContent(new Dictionary<string,string> { ["id"] = "9223372036854775807", ["read"] = "true" }));
                if (invalidRead.StatusCode != HttpStatusCode.BadRequest) throw new Exception("CSRF was not enforced.");
                using var request = new HttpRequestMessage(HttpMethod.Post, route + "?handler=Read") { Content = new FormUrlEncodedContent(new Dictionary<string,string> { ["id"] = "9223372036854775807", ["read"] = "true" }) };
                request.Headers.Add("RequestVerificationToken", token);
                using var missingRead = await client.SendAsync(request);
                if (missingRead.StatusCode != HttpStatusCode.NotFound) throw new Exception("Missing/foreign read action was not denied.");
                using var negotiate = await client.PostAsync("/notifications/hub/negotiate?negotiateVersion=1", new StringContent(""));
                if (negotiate.StatusCode != HttpStatusCode.OK) throw new Exception("Authenticated real-time negotiation failed.");
                using var delivery = await client.GetAsync(route + "?handler=Delivery");
                if (delivery.StatusCode != HttpStatusCode.OK) throw new Exception("Delivery status failed.");
                checkedCount++; Console.WriteLine($"PASS notification centre, inbox, ownership, CSRF and real-time handshake: {member.Role.RoleCode}/{company.Code}");
            }
        }
        using var anonymous = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = endpoint };
        using var denied = await anonymous.PostAsync("/notifications/hub/negotiate?negotiateVersion=1", new StringContent(""));
        if (denied.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.Unauthorized)) throw new Exception("Anonymous real-time connection was allowed.");
        Console.WriteLine($"Notification HTTP checks passed for {checkedCount} available role/company combinations. No business actions or email sends performed.");
    }

    public static async Task BrowserPreviewAsync(HrmsDbContext db, IConfiguration config, string baseUrl)
    {
        var endpoint = new Uri(baseUrl);
        if (endpoint.Host != "127.0.0.1" || endpoint.Scheme != "http") throw new ArgumentException("Preview requires an isolated 127.0.0.1 QA server, not localhost/user sessions.");
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o => o.XmlRepository =
            new SqlDataProtectionKeyRepository(config.GetConnectionString("HRMS")!, Path.Combine(Path.GetTempPath(), "notification-check-keys")));
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Cookies", "v2");
        var member = await db.UserRoles.Include(x => x.User).Include(x => x.Role).FirstAsync(x => x.Role.RoleCode == "SYSTEM_DEVELOPER" && x.User.IsActive && !x.User.MustChangePassword && x.User.DeletedAt == null);
        var companies = await new CompanyContextService(db).GetAllowedAsync(member.UserId); var company = companies.First();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, member.UserId.ToString()), new(ClaimTypes.Role, member.Role.RoleCode), new(ClaimTypes.Email, member.User.Email), new("role_name", member.Role.RoleName), SessionStamp.ClaimFor(member.User.PasswordChangedAt) };
        if (member.User.EmployeeId.HasValue) claims.Add(new("employee_id", member.User.EmployeeId.Value.ToString()));
        claims.AddRange(CompanyClaims.Build(company, companies.Count > 1));
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")), new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5) }, "Cookies");
        var nonce = Guid.NewGuid().ToString("N");
        // CLI-only, one-use loopback bridge to the same temporary test cookie used
        // above. No new app authentication endpoints and no actual login/password.
        using var listener = new HttpListener(); listener.Prefixes.Add("http://127.0.0.1:7268/"); listener.Start();
        Console.WriteLine("Temporary QA preview: http://127.0.0.1:7268/" + nonce);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
            if (context.Request.RemoteEndPoint == null || !IPAddress.IsLoopback(context.Request.RemoteEndPoint.Address) || context.Request.Url?.AbsolutePath != "/" + nonce)
            { context.Response.StatusCode = 404; context.Response.Close(); continue; }
            context.Response.SetCookie(new Cookie("HRMS.Auth", new TicketDataFormat(protector).Protect(ticket), "/") { HttpOnly = true });
            context.Response.StatusCode = 302; context.Response.RedirectLocation = endpoint.ToString().TrimEnd('/') + "/Dashboard/notifications";
            context.Response.Close(); break;
        }
        Console.WriteLine("QA preview bridge closed. The isolated test cookie expires in five minutes.");
    }
}
