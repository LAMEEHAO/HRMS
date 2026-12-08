using System.Net;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class MergePageChecks
{
    public static async Task RunAsync(HrmsDbContext db, IConfiguration config, string baseUrl)
    {
        var endpoint = new Uri(baseUrl);
        if (!endpoint.IsLoopback) throw new ArgumentException("Use a loopback test server.");
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o =>
            o.XmlRepository = new SqlDataProtectionKeyRepository(config.GetConnectionString("HRMS")!, Path.Combine(Path.GetTempPath(), "no-legacy-merge-check-keys")));
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Cookies", "v2");
        var member = await db.UserRoles.Include(r => r.User).Include(r => r.Role)
            .FirstAsync(r => r.Role.RoleCode == "HR_MANAGER" && r.User.IsActive && r.User.DeletedAt == null);
        var companies = await new CompanyContextService(db).GetAllowedAsync(member.UserId);
        var rendered = 0; var denied = 0;
        foreach (var company in companies)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, member.UserId.ToString()), new(ClaimTypes.Role, member.Role.RoleCode),
                new(ClaimTypes.Email, member.User.Email), SessionStamp.ClaimFor(member.User.PasswordChangedAt) };
            if (member.User.EmployeeId.HasValue) claims.Add(new("employee_id", member.User.EmployeeId.Value.ToString()));
            claims.AddRange(CompanyClaims.Build(company, companies.Count > 1));
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")),
                new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10) }, "Cookies");
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new CookieContainer() };
            handler.CookieContainer.Add(endpoint, new Cookie("HRMS.Auth", new TicketDataFormat(protector).Protect(ticket), "/"));
            using var client = new HttpClient(handler) { BaseAddress = endpoint };
            var beforeDays = await db.CompanyWorkingDays.CountAsync();
            foreach (var path in new[] {
                "/Leave/CompanyCalendar?tab=settings", "/Leave/LeaveSetup", "/Leave/LeaveApproval", "/Leave/LeaveRecord",
                "/Payroll/PayrollRecords", "/Payroll/PayrollAudit", "/Payroll/PayrollSetup", "/Payroll/OvertimeApproval",
                "/Dashboard/hr-manager/recruitment-workflow/requisitions?Tab=active",
                "/Dashboard/hr-manager/recruitment-workflow/requisitions?Tab=fulfilled",
                "/Dashboard/hr-manager/recruitment-workflow/requisitions?Tab=all",
                "/Dashboard/hr-manager/recruitment-workflow/requisitions?mode=add",
                "/Dashboard/hr-manager/recruitment/candidates-applicants",
                "/Dashboard/hr-manager/recruitment/job-vacancies" })
            {
                using var response = await client.GetAsync(path);
                var accessDeniedRedirect = response.StatusCode == HttpStatusCode.Found
                    && response.Headers.Location?.ToString().Contains("access-denied", StringComparison.OrdinalIgnoreCase) == true;
                if (response.StatusCode == HttpStatusCode.Forbidden || accessDeniedRedirect) { denied++; Console.WriteLine($"SCOPED HR company {company.Id}: {path}"); continue; }
                if (response.StatusCode != HttpStatusCode.OK) throw new Exception($"Merged page returned HTTP {(int)response.StatusCode}: {path}, company {company.Id}; redirect={response.Headers.Location?.ToString().Split('?')[0]}");
                var html = await response.Content.ReadAsStringAsync();
                if (path == "/Payroll/PayrollRecords" && System.Text.RegularExpressions.Regex.IsMatch(html, "<button[^>]*class=\"[^\"]*payroll-delete-test-button")) throw new Exception("Live payroll deletion is exposed.");
                if (path.EndsWith("candidates-applicants") && !html.Contains("candidate-stats-grid")) throw new Exception("New candidate cards are missing.");
                rendered++; Console.WriteLine($"PASS HR company {company.Id}: {path}");
            }
            if (await db.CompanyWorkingDays.CountAsync() != beforeDays) throw new Exception("Read-only page checks changed working-day records.");
        }
        using var anonymous = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = endpoint };
        using var deniedCalendar = await anonymous.GetAsync("/Leave/CompanyCalendar");
        if (deniedCalendar.StatusCode != HttpStatusCode.Found) throw new Exception("Company calendar is accessible anonymously.");
        Console.WriteLine($"Merged-page read-only checks: {rendered} rendered, {denied} permission-scoped, {companies.Count} HR company workspaces. Calendar GET wrote no working-day rows.");
    }
}
