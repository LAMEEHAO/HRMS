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
                var pipelineBody=await Page(client,$"/Dashboard/system-developer/recruitment/{section}");
                if(section=="job-vacancies"&&(pipelineBody.Contains("Hiring decisions")||pipelineBody.Contains("Onboarding tasks")||pipelineBody.Contains("Email delivery")))throw new Exception("Supporting tools leaked into the five-stage recruitment navigation.");
                var tabStart=pipelineBody.IndexOf("<nav class=\"recruitment-tabs\"",StringComparison.Ordinal);
                var tabs=tabStart>=0?pipelineBody[tabStart..]:"";
                if(section=="job-vacancies"&&(!tabs.Contains("Requisitions")||tabs.IndexOf("Requisitions",StringComparison.Ordinal)>tabs.IndexOf("Job vacancies",StringComparison.Ordinal)))throw new Exception("Requisitions is not the first Recruitment Management tab.");
                if(section!="recruitment-records")await Page(client,$"/Dashboard/system-developer/recruitment/{section}?mode=add");
                if(section=="candidates-applicants"&&(!pipelineBody.Contains("candidate-status-summary")||!pipelineBody.Contains("All vacancies")||!pipelineBody.Contains("Applied from")))throw new Exception("Candidate screening workspace filters or status summary did not render.");
            }
            var requisitions=await Page(client,"/Dashboard/system-developer/recruitment-workflow/requisitions");
            if(!requisitions.Contains("Final approver · Super Admin")||!requisitions.Contains("Job vacancies")||!requisitions.Contains("+ New requisition"))throw new Exception("Requisition creation, approval or Recruitment Management navigation is incomplete.");
            foreach(var section in new[]{"job-postings","invitations","email-delivery"})
                await Page(client,$"/Dashboard/system-developer/recruitment-workflow/{section}");
            await Redirect(client,"/Dashboard/system-developer/module/recruitment-tools","recruitment-workflow/job-postings");
            await Redirect(client,"/Dashboard/system-developer/module/hiring-requests","recruitment-workflow/requisitions");
            await Redirect(client,"/Dashboard/system-developer/module/my-interviews","recruitment/interviews");
            await Redirect(client,"/Dashboard/system-developer/recruitment-workflow/decisions","recruitment/candidates-applicants");
            await Redirect(client,"/Dashboard/system-developer/recruitment-workflow/onboarding-tasks","recruitment/recruitment-records");
            foreach(var section in new[]{"module-setup","access-right-setup"})
            {
                var setupBody=await Page(client,$"/Dashboard/system-developer/module/{section}");
                foreach(var removed in new[]{"Internal Job Vacancies","Department Vacancies","Hiring Requests","My Interviews"})
                    if(setupBody.Contains(removed,StringComparison.OrdinalIgnoreCase))throw new Exception($"Retired Recruitment page still appears in {section}: {removed}");
            }
            Console.WriteLine("PASS Recruitment pages render for assigned company "+company.Id);
        }
        var hr=await db.UserRoles.Include(r=>r.User).Include(r=>r.Role).FirstOrDefaultAsync(r=>r.Role.RoleCode=="HR_MANAGER"&&r.User.IsActive&&r.User.DeletedAt==null);
        if(hr!=null)
        {
            var assigned=(await new CompanyContextService(db).GetAllowedAsync(hr.UserId)).FirstOrDefault();
            if(assigned!=null)
            {
                var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,hr.UserId.ToString()),new(ClaimTypes.Role,hr.Role.RoleCode),new(ClaimTypes.Email,hr.User.Email)};
                claims.AddRange(CompanyClaims.Build(assigned,false));
                var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
                using var handler=new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()};
                handler.CookieContainer.Add(endpoint,new Cookie("HRMS.Auth",new TicketDataFormat(protection).Protect(ticket),"/"));
                using var client=new HttpClient(handler){BaseAddress=endpoint};
                using var response=await client.GetAsync("/Dashboard/hr-manager/recruitment-workflow/email-delivery");
                var denied=response.StatusCode==HttpStatusCode.Forbidden
                    || response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found
                        && response.Headers.Location?.ToString().Contains("access-denied",StringComparison.OrdinalIgnoreCase)==true;
                if(!denied)throw new Exception($"Email delivery status was not restricted to administrators ({(int)response.StatusCode}).");
                Console.WriteLine("PASS Email delivery status is restricted to administrators");
            }
        }
        using var anonymous=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=endpoint};
        var page=await anonymous.GetAsync("/Recruitment/Candidate?token=invalid");
        if(page.StatusCode!=HttpStatusCode.OK||!page.Headers.CacheControl!.NoStore)throw new Exception("Anonymous candidate error page/cache policy failed.");
        var body=await page.Content.ReadAsStringAsync();
        if(!body.Contains("invalid or expired")||body.Contains("IdentityNumber"))throw new Exception("Invalid candidate link disclosed a form.");
        var post=await anonymous.PostAsync("/Recruitment/Candidate?token=invalid",new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","submit"}}));
        if(post.StatusCode!=HttpStatusCode.BadRequest)throw new Exception("Candidate antiforgery check failed.");
        var apply=await anonymous.GetAsync("/Recruitment/Apply?token=invalid");
        if(apply.StatusCode!=HttpStatusCode.OK||!apply.Headers.CacheControl!.NoStore)throw new Exception("Anonymous vacancy application error page/cache policy failed.");
        var applyBody=await apply.Content.ReadAsStringAsync();
        if(!applyBody.Contains("closed or no longer accepting")||applyBody.Contains("Continue application"))throw new Exception("Invalid public vacancy link disclosed an application form.");
        var applyPost=await anonymous.PostAsync("/Recruitment/Apply?token=invalid",new FormUrlEncodedContent([]));
        if(applyPost.StatusCode!=HttpStatusCode.BadRequest)throw new Exception("Public vacancy application antiforgery check failed.");
        Console.WriteLine("PASS Public application/invitation access, no-store and antiforgery validation");
    }
    static async Task<string> Page(HttpClient client,string path)
    {
        using var response=await client.GetAsync(path);
        if(response.StatusCode!=HttpStatusCode.OK)throw new Exception($"Recruitment HTTP check failed: {(int)response.StatusCode} {path}");
        return await response.Content.ReadAsStringAsync();
    }
    static async Task Redirect(HttpClient client,string path,string expected)
    {
        using var response=await client.GetAsync(path);
        if(response.StatusCode!=HttpStatusCode.Redirect||response.Headers.Location?.ToString().Contains(expected,StringComparison.OrdinalIgnoreCase)!=true)
            throw new Exception($"Recruitment redirect check failed: {(int)response.StatusCode} {path} -> {response.Headers.Location}");
    }
}
