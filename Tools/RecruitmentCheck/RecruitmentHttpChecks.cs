using System.Net;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

internal static class RecruitmentHttpChecks
{
    public static async Task RunAsync(HrmsDbContext db,IConfiguration config,string baseUrl)
    {
        var endpoint=new Uri(baseUrl);
        if(!endpoint.IsLoopback)throw new ArgumentException("HTTP checks are restricted to loopback.");
        db.ChangeTracker.Clear();
        var member=await db.UserRoles.Include(r=>r.User).Include(r=>r.Role).FirstAsync(r=>r.Role.RoleCode=="SYSTEM_DEVELOPER"&&r.User.IsActive&&r.User.DeletedAt==null);
        var companies=await new CompanyContextService(db).GetAllowedAsync(member.UserId);
        var collection=new ServiceCollection();
        collection.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o=>o.XmlRepository=new SqlDataProtectionKeyRepository(config.GetConnectionString("HRMS")!,Path.Combine(Path.GetTempPath(),"no-legacy-recruitment-http-keys")));
        using var services=collection.BuildServiceProvider();
        var protection=services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware","Cookies","v2");
        foreach(var company in companies)
        {
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,member.UserId.ToString()),new(ClaimTypes.Role,member.Role.RoleCode),new(ClaimTypes.Email,member.User.Email)};
            claims.AddRange(CompanyClaims.Build(company,companies.Count>1));
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
            using var handler=new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()};
            handler.CookieContainer.Add(endpoint,new Cookie("HRMS.Auth",new TicketDataFormat(protection).Protect(ticket),"/"));
            using var client=new HttpClient(handler){BaseAddress=endpoint};
            foreach(var section in new[]{"job-vacancies","candidates-applicants","interviews","job-offers","recruitment-records"})
            {
                await Page(client,$"/Dashboard/system-developer/recruitment/{section}");
                if(section!="recruitment-records")await Page(client,$"/Dashboard/system-developer/recruitment/{section}?mode=add");
            }
            foreach(var section in new[]{"requisitions","job-postings","invitations","decisions","onboarding-tasks","email-delivery"})
                await Page(client,$"/Dashboard/system-developer/recruitment-workflow/{section}");
            foreach(var section in new[]{"module-setup","access-right-setup"})await Page(client,$"/Dashboard/system-developer/module/{section}");
            Console.WriteLine("PASS Recruitment pages render for assigned company "+company.Id);
        }
        using var anonymous=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=endpoint};
        var page=await anonymous.GetAsync("/Recruitment/Candidate?token=invalid");
        if(page.StatusCode!=HttpStatusCode.OK||!page.Headers.CacheControl!.NoStore)throw new Exception("Anonymous candidate error page/cache policy failed.");
        var body=await page.Content.ReadAsStringAsync();
        if(!body.Contains("invalid or expired")||body.Contains("IdentityNumber"))throw new Exception("Invalid candidate link disclosed a form.");
        var post=await anonymous.PostAsync("/Recruitment/Candidate?token=invalid",new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","submit"}}));
        if(post.StatusCode!=HttpStatusCode.BadRequest)throw new Exception("Candidate antiforgery check failed.");
        Console.WriteLine("PASS Public invitation access, no-store and antiforgery validation");
    }
    static async Task Page(HttpClient client,string path)
    {
        using var response=await client.GetAsync(path);
        if(response.StatusCode!=HttpStatusCode.OK)throw new Exception($"Recruitment HTTP check failed: {(int)response.StatusCode} {path}");
    }
}
