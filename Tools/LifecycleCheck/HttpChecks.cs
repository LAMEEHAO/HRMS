using System.Net;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Services;
using HrmsLogin.Models;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using HrmsLogin.Options;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

static class HttpChecks
{
    public static async Task Run(HrmsDbContext db,string root,string url)
    {
        // A short-lived, local-only test principal: never print or persist its cookie.
        if(!Uri.TryCreate(url,UriKind.Absolute,out var endpoint)||!endpoint.IsLoopback)throw new ArgumentException("HTTP checks may only target localhost.");
        var users=await db.UserRoles.Include(r=>r.User).Include(r=>r.Role).Where(r=>(r.Role.RoleCode=="SUPER_ADMIN"||r.Role.RoleCode=="SYSTEM_DEVELOPER"||r.Role.RoleCode=="HR_MANAGER")&&r.User.IsActive&&r.User.DeletedAt==null&&r.IsPrimary).ToListAsync();
        var provider=DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(root,".data-protection")),b=>b.SetApplicationName(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar));
        var protector=provider.CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware","Cookies","v2");
        using var cache=new MemoryCache(new MemoryCacheOptions());
        var navigation=new NavigationPermissionService(db,new RoleDashboardCatalog(),cache,new NavigationCacheSignal(),Options.Create(new NavigationOptions{DatabaseDriven=true,CacheSeconds=0}),NullLogger<NavigationPermissionService>.Instance);
        foreach(var user in users)
        {
        var choices=await new CompanyContextService(db).GetAllowedAsync(user.UserId);
        var role=user.Role.RoleCode;var slug=role.ToLowerInvariant().Replace('_','-');
        foreach(var company in choices)
        {
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,user.UserId.ToString()),new(ClaimTypes.Role,role),new(ClaimTypes.Email,user.User.Email),new("role_name",user.Role.RoleName)};
            claims.AddRange(CompanyClaims.Build(company,choices.Count>1));
            if(user.User.EmployeeId is {} employeeId)claims.Add(new("employee_id",employeeId.ToString()));
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
            using var handler=new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()};
            handler.CookieContainer.Add(endpoint,new Cookie("HRMS.Auth",new TicketDataFormat(protector).Protect(ticket),"/"));
            using var client=new HttpClient(handler){BaseAddress=endpoint};
            using(var menu=await client.GetAsync($"/Dashboard/{slug}/module/employee-list"))
            {
                if(menu.StatusCode!=HttpStatusCode.Redirect||menu.Headers.Location?.OriginalString!=$"/Dashboard/{slug}/employee-directory/company")throw new Exception("Employee List menu lost its destination.");
                Console.WriteLine("PASS Employee List sidebar resolves to company directory");
            }
            using(var stale=await client.GetAsync("/Dashboard/old-role/module/employee-list"))
            {
                if(stale.Headers.Location?.OriginalString!=$"/Dashboard/{slug}/module/employee-list")throw new Exception("Old role URL lost requested module.");
                Console.WriteLine("PASS old role URL preserves requested module");
            }
            if(user.User.EmployeeId==null)
            {
                if(await navigation.GetModuleAccessAsync(ticket.Principal,"team-employee-list")!=null)throw new Exception("Unlinked account received team scope.");
                using var team=await client.GetAsync($"/Dashboard/{slug}/employee-directory/team");
                var deniedLocation=team.Headers.Location;
                if(deniedLocation==null||!deniedLocation.OriginalString.Contains("/Dashboard/access-denied"))throw new Exception("Denied team request did not reach access explanation.");
                using var explanation=await client.GetAsync(deniedLocation);
                if(explanation.StatusCode!=HttpStatusCode.Forbidden||!(await explanation.Content.ReadAsStringAsync()).Contains("This page is unavailable"))throw new Exception("Access explanation missing.");
                Console.WriteLine("PASS unlinked account team request shows access explanation, never dashboard redirect");
            }
            var paths=new[]{"/Dashboard/super-admin","/Dashboard/super-admin/employee-directory/company","/Dashboard/super-admin/employee-directory/company?ConfirmationDue=true","/Dashboard/super-admin/employee-directory/company?mode=add","/Dashboard/super-admin/employee-lifecycle/assignment","/Dashboard/super-admin/employee-lifecycle/exit","/Dashboard/super-admin/employee-lifecycle/history"}
                .Concat(RecruitmentPaths());
            foreach(var route in paths)
            {
                var path=route.Replace("/super-admin","/"+slug);
                using var response=await client.GetAsync(path);
                var module=path.Contains("employee-directory")?"employee-list":path.Contains("/recruitment/")?path.Split("/recruitment/")[1].Split('?')[0]:null;
                var access=module!=null?await navigation.GetModuleAccessAsync(ticket.Principal,module):null;
                var requiresSensitive=module is "candidates-applicants" or "job-offers";
                if(path.Contains("mode=add")&&(access?.CanCreate!=true||(requiresSensitive&&access?.CanViewSensitive!=true)))
                {
                    if(response.StatusCode!=HttpStatusCode.Redirect&&response.StatusCode!=HttpStatusCode.Forbidden)throw new Exception("Read-only permission reached create form: "+path);
                    Console.WriteLine("PASS read-only create denied: "+path);continue;
                }
                if(response.StatusCode!=HttpStatusCode.OK)
                {
                    var body=await response.Content.ReadAsStringAsync();
                    // Error detail only; do not print page contents which can contain employee information.
                    throw new Exception($"HTTP {(int)response.StatusCode}: {path}; location={response.Headers.Location}; "+(body.Contains("could not be translated")?"EF query translation failed.":"See local server log."));
                }
                var html=await response.Content.ReadAsStringAsync();
                if(!html.Contains("dashboard-shell"))throw new Exception("Dashboard layout absent: "+path);
                Console.WriteLine($"PASS HTTP company {company.Id}: {path}");
                if(path.Contains("mode=add") && module == "job-vacancies")
                {
                    var token=Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                    if(string.IsNullOrEmpty(token))throw new Exception("Create form has no anti-forgery token.");
                    var fields=new Dictionary<string,string>{{"__RequestVerificationToken",WebUtility.HtmlDecode(token)},{"Input.Title",""},{"Input.Status","DRAFT"},{"Input.Openings","0"}};
                    using var invalid=await client.PostAsync(path,new FormUrlEncodedContent(fields));
                    var invalidHtml=await invalid.Content.ReadAsStringAsync();
                    if(invalid.StatusCode!=HttpStatusCode.OK || !invalidHtml.Contains("validation-summary-errors"))throw new Exception("Invalid vacancy form did not return inline validation.");
                    Console.WriteLine("PASS HTTP invalid POST returns inline validation (no record saved)");
                    fields.Remove("__RequestVerificationToken");
                    using var csrf=await client.PostAsync(path,new FormUrlEncodedContent(fields));
                    if(csrf.StatusCode!=HttpStatusCode.BadRequest)throw new Exception("Missing anti-forgery token not rejected.");
                    Console.WriteLine("PASS HTTP missing anti-forgery token rejected");
                }
            }
            var own=await db.Employees.Where(e=>e.CompanyId==company.Id&&e.DeletedAt==null).Select(e=>(long?)e.Id).FirstOrDefaultAsync();
            if(own.HasValue)
                foreach(var path in new[]{ $"/Dashboard/{slug}/employee-directory/company?mode=details&id={own}", $"/Dashboard/{slug}/employee-lifecycle/history?id={own}", $"/Dashboard/{slug}/employee-lifecycle/assignment?id={own}", $"/Dashboard/{slug}/employee-lifecycle/exit?id={own}" })
                    await AssertPage(client,path);
            var vacancies=await db.Set<JobVacancy>().Where(v=>v.CompanyId==company.Id&&v.DeletedAt==null).Select(v=>v.Id).Take(1).ToListAsync();
            foreach(var vacancy in vacancies)await AssertPage(client,$"/Dashboard/{slug}/recruitment/job-vacancies?mode=view&id={vacancy}");
            var applicants=await db.Set<JobApplication>().Where(a=>a.AppliedCompanyId==company.Id&&a.DeletedAt==null).Select(a=>a.Id).Take(1).ToListAsync();
            foreach(var application in applicants)await AssertPage(client,$"/Dashboard/{slug}/recruitment/candidates-applicants?mode=view&id={application}");
            var foreign=await db.Employees.Where(e=>e.CompanyId!=company.Id&&e.DeletedAt==null).Select(e=>(long?)e.Id).FirstOrDefaultAsync();
            if(foreign.HasValue)
            {
                using var denied=await client.GetAsync($"/Dashboard/{slug}/employee-directory/company?mode=details&id={foreign}");
                if(denied.StatusCode!=HttpStatusCode.NotFound)throw new Exception("Cross-company employee URL was not rejected.");
                Console.WriteLine("PASS HTTP cross-company employee URL rejected");
            }
        }
        }
    }
    static async Task AssertPage(HttpClient client,string path)
    {
        using var response=await client.GetAsync(path);
        if(response.StatusCode!=HttpStatusCode.OK)throw new Exception($"Detail HTTP {(int)response.StatusCode}: {path}");
        Console.WriteLine("PASS HTTP detail: "+path);
    }
    static IEnumerable<string> RecruitmentPaths()
    {
        foreach(var section in new[]{"job-vacancies","candidates-applicants","interviews","job-offers","recruitment-records"})
        {
            yield return "/Dashboard/super-admin/recruitment/"+section;
            if(section!="recruitment-records")yield return "/Dashboard/super-admin/recruitment/"+section+"?mode=add";
        }
    }
}
