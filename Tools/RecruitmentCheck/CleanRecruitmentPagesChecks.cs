using System.Net;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class CleanRecruitmentPagesChecks
{
    public static async Task RunAsync(HrmsDbContext db, IConfiguration config, string baseUrl)
    {
        var endpoint = new Uri(baseUrl);
        if (!endpoint.IsLoopback) throw new ArgumentException("Use a loopback server.");

        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o =>
            o.XmlRepository = new SqlDataProtectionKeyRepository(
                config.GetConnectionString("HRMS")!,
                Path.Combine(Path.GetTempPath(), "no-legacy-clean-check-keys")));
        using var provider = services.BuildServiceProvider();
        var protector = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector(
            "Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware", "Cookies", "v2");

        var member = await db.UserRoles.Include(r => r.User).Include(r => r.Role)
            .FirstAsync(r => r.Role.RoleCode == "HR_MANAGER" && r.User.IsActive && r.User.DeletedAt == null);

        var companies = await new CompanyContextService(db).GetAllowedAsync(member.UserId);
        var company = companies.First();

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, member.UserId.ToString()),
            new(ClaimTypes.Role, member.Role.RoleCode),
            new(ClaimTypes.Email, member.User.Email),
            SessionStamp.ClaimFor(member.User.PasswordChangedAt)
        };
        if (member.User.EmployeeId.HasValue)
            claims.Add(new("employee_id", member.User.EmployeeId.Value.ToString()));
        claims.AddRange(CompanyClaims.Build(company, companies.Count > 1));

        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")),
            new AuthenticationProperties { IssuedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(10) },
            "Cookies");

        using var handler = new HttpClientHandler { AllowAutoRedirect = true, CookieContainer = new CookieContainer() };
        handler.CookieContainer.Add(endpoint, new Cookie("HRMS.Auth", new TicketDataFormat(protector).Protect(ticket), "/"));
        using var client = new HttpClient(handler) { BaseAddress = endpoint };

        var testPaths = new[]
        {
            "/Dashboard/RecruitmentOverview",
            "/Dashboard/RecruitmentRequisitions",
            "/Dashboard/RecruitmentVacancies",
            "/Dashboard/RecruitmentCandidates",
            "/Dashboard/RecruitmentInterviews",
            "/Dashboard/RecruitmentOffers",
            "/Dashboard/RecruitmentOnboarding",
            "/Dashboard/RecruitmentEmailDelivery",
            "/Dashboard/RecruitmentSetup",
            "/Dashboard/RecruitmentReferenceLists"
        };

        foreach (var path in testPaths)
        {
            using var response = await client.GetAsync(path);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new Exception($"Page {path} failed with HTTP {(int)response.StatusCode}");
            }
            var html = await response.Content.ReadAsStringAsync();
            if (html.Contains("An error occurred while processing your request") || html.Contains("SqlException") || html.Contains("NullReferenceException"))
            {
                throw new Exception($"Page {path} rendered an error page or exception!");
            }
            Console.WriteLine($"PASS Clean page check: {path} (HTTP 200 OK, {html.Length} bytes)");
        }

        // Test "+ New requisition" mode
        var newReqPath = "/Dashboard/hr-manager/recruitment-workflow/requisitions?mode=add";
        using var newReqResponse = await client.GetAsync(newReqPath);
        if (newReqResponse.StatusCode != HttpStatusCode.OK)
            throw new Exception($"New requisition path {newReqPath} failed with HTTP {(int)newReqResponse.StatusCode}");
        var newReqHtml = await newReqResponse.Content.ReadAsStringAsync();
        if (newReqHtml.Contains("recruitment-tabs"))
            throw new Exception("New requisition form still contains recruitment tabs navigation!");
        if (newReqHtml.Contains("Request approved headcount before opening a job vacancy."))
            throw new Exception("New requisition form still contains requisition list header subtitle!");
        if (newReqHtml.Contains("recruitment-flow"))
            throw new Exception("New requisition form still contains workflow progress bar!");
        if (!newReqHtml.Contains("requisition-editor") || !newReqHtml.Contains("New requisition"))
            throw new Exception("New requisition form editor is missing!");
        Console.WriteLine("PASS New requisition view displays ONLY the requisition form without tabs, header, or progress bar.");
    }
}
