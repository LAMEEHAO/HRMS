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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;

static class HttpChecks
{
    static HashSet<long> SystemGroupIds=[];
    public static async Task Run(HrmsDbContext db,string root,string url)
    {
        // A short-lived, local-only test principal: never print or persist its cookie.
        if(!Uri.TryCreate(url,UriKind.Absolute,out var endpoint)||!endpoint.IsLoopback)throw new ArgumentException("HTTP checks may only target localhost.");
        var users=await db.UserRoles.Include(r=>r.User).Include(r=>r.Role).Where(r=>(r.Role.RoleCode=="SUPER_ADMIN"||r.Role.RoleCode=="SYSTEM_DEVELOPER"||r.Role.RoleCode=="HR_MANAGER")&&r.User.IsActive&&r.User.DeletedAt==null&&r.IsPrimary).ToListAsync();
        var configuration=new ConfigurationBuilder().SetBasePath(root).AddJsonFile("appsettings.json").AddUserSecrets("hqhrms-local-development").AddEnvironmentVariables().Build();
        var services=new ServiceCollection();
        services.AddDataProtection().SetApplicationName("HQHRMS").AddKeyManagementOptions(o=>o.XmlRepository=new SqlDataProtectionKeyRepository(configuration.GetConnectionString("HRMS")!,Path.Combine(Path.GetTempPath(),"hrms-http-verifier-keys")));
        using var serviceProvider=services.BuildServiceProvider();
        var provider=serviceProvider.GetRequiredService<IDataProtectionProvider>();
        var protector=provider.CreateProtector("Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware","Cookies","v2");
        using var cache=new MemoryCache(new MemoryCacheOptions());
        SystemGroupIds=(await db.Roles.Where(r=>r.RoleCode=="SUPER_ADMIN"||r.RoleCode=="SYSTEM_DEVELOPER").Select(r=>r.Id).ToListAsync()).ToHashSet();
        var navigation=new NavigationPermissionService(db,new RoleDashboardCatalog(),cache,new NavigationCacheSignal(),Options.Create(new NavigationOptions{DatabaseDriven=true,CacheSeconds=0}),NullLogger<NavigationPermissionService>.Instance);
        foreach(var user in users)
        {
        var choices=await new CompanyContextService(db).GetAllowedAsync(user.UserId);
        var role=user.Role.RoleCode;var slug=role.ToLowerInvariant().Replace('_','-');
        foreach(var company in choices)
        {
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,user.UserId.ToString()),new(ClaimTypes.Role,role),new(ClaimTypes.Email,user.User.Email),new("role_name",user.Role.RoleName),SessionStamp.ClaimFor(user.User.PasswordChangedAt)};
            claims.AddRange(CompanyClaims.Build(company,choices.Count>1));
            if(user.User.EmployeeId is {} employeeId)claims.Add(new("employee_id",employeeId.ToString()));
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
            using var handler=new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()};
            handler.CookieContainer.Add(endpoint,new Cookie("HRMS.Auth",new TicketDataFormat(protector).Protect(ticket),"/"));
            using var client=new HttpClient(handler){BaseAddress=endpoint};
            using(var menu=await client.GetAsync($"/Dashboard/{slug}/module/employee-list"))
            {
                if(menu.StatusCode!=HttpStatusCode.Redirect||menu.Headers.Location?.OriginalString!=$"/Dashboard/{slug}/employee-directory/company")throw new Exception($"Employee List menu lost its destination ({role}, company {company.Id}): HTTP {(int)menu.StatusCode} -> {menu.Headers.Location}");
                Console.WriteLine("PASS Employee List sidebar resolves to company directory");
            }
            foreach(var retiredSlug in new[]{"employment-information","bank-information","documents"})
            {
                // Retired Employee Profile pages: old links land on Employee List instead of an error.
                using var retired=await client.GetAsync($"/Dashboard/{slug}/module/{retiredSlug}");
                if(retired.StatusCode!=HttpStatusCode.Redirect||retired.Headers.Location?.OriginalString!=$"/Dashboard/{slug}/employee-directory/company")throw new Exception("Retired Employee Profile URL did not redirect to Employee List: "+retiredSlug);
                Console.WriteLine("PASS retired Employee Profile URL redirects to Employee List: "+retiredSlug);
            }
            using(var stale=await client.GetAsync("/Dashboard/old-role/module/employee-list"))
            {
                if(stale.Headers.Location?.OriginalString!=$"/Dashboard/{slug}/module/employee-list")throw new Exception("Old role URL lost requested module.");
                Console.WriteLine("PASS old role URL preserves requested module");
            }
            if(await navigation.GetModuleAccessAsync(ticket.Principal,"module-setup")!=null)
            {
                using var moduleSetup=await client.GetAsync($"/Dashboard/{slug}/module/module-setup");
                var moduleHtml=await moduleSetup.Content.ReadAsStringAsync();
                if(moduleSetup.StatusCode!=HttpStatusCode.OK||moduleHtml.Contains("EMP_PROFILE",StringComparison.OrdinalIgnoreCase)||moduleHtml.Contains("SELF_SERVICE",StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Internal Employee Profile/My Profile branches leaked into Module Setup.");
                if(!moduleHtml.Contains("EMPLOYEE_LIST",StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Module Setup lost the user-facing Employee List module.");
                Console.WriteLine("PASS Module Setup hides internal profile branches and keeps Employee List");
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
            using(var addRedirect=await client.GetAsync($"/Dashboard/{slug}/employee-directory/company?mode=add"))
            {
                if(addRedirect.StatusCode!=HttpStatusCode.Redirect||addRedirect.Headers.Location?.OriginalString!=$"/Dashboard/{slug}/add-employee")throw new Exception("Employee List add mode did not redirect to Add Employee.");
                Console.WriteLine("PASS Employee List add mode redirects to Add Employee");
            }
            await AddEmployeeChecks(client,new AddEmployeeAccessService(navigation),ticket.Principal,slug);
            // User Group Setup / User Access Group Setup render for whoever can open them, including a selected
            // system-account group and a selected person (locked for non-system accounts).
            var superAdminGroup=await db.Roles.Where(r=>r.RoleCode=="SUPER_ADMIN").Select(r=>r.Id).FirstAsync();
            var listedUser=await db.Users.Where(u=>u.EmployeeId!=null&&u.DeletedAt==null&&db.Employees.Any(e=>e.Id==u.EmployeeId&&e.CompanyId==company.Id)).Select(u=>(long?)u.Id).FirstOrDefaultAsync();
            if(await navigation.GetModuleAccessAsync(ticket.Principal,"user-group-setup")!=null)
                await AssertPage(client,$"/Dashboard/{slug}/module/user-group-setup?selectedId={superAdminGroup}");
            if(await navigation.GetModuleAccessAsync(ticket.Principal,"user-access-group-setup")!=null)
                await AssertPage(client,$"/Dashboard/{slug}/module/user-access-group-setup"+(listedUser.HasValue?$"?userId={listedUser}":""));
            var paths=new[]{"/Dashboard/super-admin","/Dashboard/super-admin/employee-directory/company","/Dashboard/super-admin/employee-directory/company?ConfirmationDue=true","/Dashboard/super-admin/employee-lifecycle/assignment","/Dashboard/super-admin/employee-lifecycle/exit","/Dashboard/super-admin/employee-lifecycle/history"}
                .Concat(RecruitmentPaths());
            foreach(var route in paths)
            {
                var path=route.Replace("/super-admin","/"+slug);
                using var response=await client.GetAsync(path);
                var module=path.Contains("employee-directory")?"employee-list":path.Contains("/recruitment/")?path.Split("/recruitment/")[1].Split('?')[0]:null;
                var access=module!=null?await navigation.GetModuleAccessAsync(ticket.Principal,path.Contains("/recruitment/")?RecruitmentModuleSlugs.Canonical:module):null;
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
            {
                foreach(var path in new[]{ $"/Dashboard/{slug}/employee-lifecycle/history?id={own}", $"/Dashboard/{slug}/employee-lifecycle/assignment?id={own}", $"/Dashboard/{slug}/employee-lifecycle/exit?id={own}" })
                    await AssertPage(client,path);
                // Employee List details shows the full profile (the retired Employee Profile pages), with the Part B login card spot.
                var detailsPath=$"/Dashboard/{slug}/employee-directory/company?mode=details&id={own}";
                using var details=await client.GetAsync(detailsPath);
                var detailsHtml=await details.Content.ReadAsStringAsync();
                if(details.StatusCode!=HttpStatusCode.OK||!new[]{"id=\"employee-employment\"","id=\"employee-assignments\"","id=\"employee-login\"","id=\"employee-personal\"","id=\"employee-contact\"","id=\"employee-emergency\"","id=\"employee-dependants\"","id=\"employee-documents\""}.All(detailsHtml.Contains))
                    throw new Exception("Employee details is missing a profile card: "+detailsPath);
                var sensitive=(await navigation.GetModuleAccessAsync(ticket.Principal,"employee-list"))?.CanViewSensitive==true;
                if(sensitive!=detailsHtml.Contains("id=\"employee-bank\"")||sensitive!=detailsHtml.Contains("id=\"employee-statutory\""))
                    throw new Exception("Sensitive employee cards do not follow View sensitive on Employee List: "+detailsPath);
                Console.WriteLine($"PASS HTTP detail shows every profile card (sensitive cards {(sensitive?"shown":"hidden")}): {detailsPath}");
            }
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
        await MustChangePasswordChecks(db,endpoint,protector,users.FirstOrDefault());
    }

    static HttpClient Client(Uri endpoint,AuthenticationTicket ticket,IDataProtector protector,out HttpClientHandler handler)
    {
        handler=new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()};
        handler.CookieContainer.Add(endpoint,new Cookie("HRMS.Auth",new TicketDataFormat(protector).Protect(ticket),"/"));
        return new HttpClient(handler){BaseAddress=endpoint};
    }

    /// <summary>
    /// Forced password change against the running app. The app reads the database flag on
    /// every request, which a rolled-back transaction here cannot show it, so ONE short-lived
    /// test login is committed (random unusable password, linked to an employee that has no
    /// login, no group, no company grant) and deleted in finally. Nothing else is written:
    /// only GETs, a rejected POST (wrong current password) and sign-out are exercised.
    /// </summary>
    static async Task MustChangePasswordChecks(HrmsDbContext db,Uri endpoint,IDataProtector protector,UserRole? existing)
    {
        // Stale claim: an existing account whose flag is false, with a forged must-change claim, is let through
        // and gets its cookie re-issued without the claim.
        if(existing!=null)
        {
            var flag=await db.Users.Where(u=>u.Id==existing.UserId).Select(u=>u.MustChangePassword).SingleAsync();
            var choices=await new CompanyContextService(db).GetAllowedAsync(existing.UserId);
            if(!flag&&choices.Count>0)
            {
                var slug=existing.Role.RoleCode.ToLowerInvariant().Replace('_','-');
                var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,existing.UserId.ToString()),new(ClaimTypes.Role,existing.Role.RoleCode),new("role_name",existing.Role.RoleName),new(MustChangePasswordMiddleware.ClaimType,"true")};
                claims.AddRange(CompanyClaims.Build(choices[0],choices.Count>1));
                if(existing.User.EmployeeId is {} linked)claims.Add(new("employee_id",linked.ToString()));
                var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
                using var client=Client(endpoint,ticket,protector,out var handler);
                using var response=await client.GetAsync($"/Dashboard/{slug}");
                if(response.StatusCode!=HttpStatusCode.OK||!response.Headers.TryGetValues("Set-Cookie",out var set)||!set.Any(c=>c.StartsWith("HRMS.Auth")))
                    throw new Exception($"Stale must-change claim was not cleared: HTTP {(int)response.StatusCode} {response.Headers.Location}");
                Console.WriteLine("PASS HTTP stale must-change claim (database flag off) passes and the cookie is re-issued");
                handler.Dispose();
            }
            else Console.WriteLine("SKIP HTTP stale must-change claim: sample account already flagged or without company");
        }

        // Sweep test logins a killed earlier run left committed (between the insert and its
        // finally). Only this check's reserved pattern is touched; group rows go first.
        const string testLoginPattern="rb-mustchange-%@example.invalid";
        var leftovers=await db.Users.Where(u=>EF.Functions.Like(u.Email,testLoginPattern)).Select(u=>u.Id).ToListAsync();
        if(leftovers.Count>0)
        {
            await db.UserRoles.Where(r=>leftovers.Contains(r.UserId)).ExecuteDeleteAsync();
            await db.Users.Where(u=>leftovers.Contains(u.Id)).ExecuteDeleteAsync();
            if(await db.Users.AnyAsync(u=>EF.Functions.Like(u.Email,testLoginPattern)))throw new Exception("Leftover HTTP test logins could not be removed.");
            Console.WriteLine($"PASS HTTP swept {leftovers.Count} leftover test login(s) from an earlier run");
        }

        var target=await (from e in db.Employees join c in db.Companies on e.CompanyId equals c.Id
                where e.DeletedAt==null&&e.IsActive&&c.IsActive&&c.DeletedAt==null&&!db.Users.Any(u=>u.EmployeeId==e.Id)
                orderby e.Id select new{e.Id,e.CompanyId}).FirstOrDefaultAsync();
        if(target==null){Console.WriteLine("SKIP HTTP forced password change: no employee without a login");return;}
        var hasher=new Microsoft.AspNetCore.Identity.PasswordHasher<UserAccount>();
        var testUser=new UserAccount{EmployeeId=target.Id,Email=$"rb-mustchange-{Guid.NewGuid():N}@example.invalid",IsActive=true,MustChangePassword=true,CreatedAt=DateTimeOffset.UtcNow,UpdatedAt=DateTimeOffset.UtcNow};
        testUser.PasswordHash=hasher.HashPassword(testUser,Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24))+"aA1!");
        db.Users.Add(testUser);await db.SaveChangesAsync();
        var testUserId=testUser.Id;db.ChangeTracker.Clear();
        Exception? checkFailure=null;
        try
        {
            var choices=await new CompanyContextService(db).GetAllowedAsync(testUserId);
            if(choices.Count!=1||choices[0].Id!=target.CompanyId)throw new Exception("Employee-linked test login did not resolve exactly its home company.");
            Console.WriteLine("PASS HTTP employee-linked login without company grant resolves its home company");
            // No must-change claim on purpose: the database flag alone must gate the account.
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,testUserId.ToString()),new(ClaimTypes.Role,"EMPLOYEE"),new("role_name","Employee"),new("employee_id",target.Id.ToString())};
            claims.AddRange(CompanyClaims.Build(choices[0],false));
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
            using var client=Client(endpoint,ticket,protector,out var handler);
            foreach(var path in new[]{"/Dashboard/employee","/Dashboard/Index","/Dashboard/hr-manager/add-employee","/Dashboard/hr-manager/employee-directory/company?mode=details&id=1","/Dashboard/super-admin/module/user-access-group-setup","/ChooseCompany","/Login"})
            {
                using var response=await client.GetAsync(path);
                if(response.StatusCode!=HttpStatusCode.Redirect||response.Headers.Location?.OriginalString.StartsWith("/ChangePassword?returnUrl=")!=true)
                    throw new Exception($"Must-change account reached {path}: HTTP {(int)response.StatusCode} {response.Headers.Location}");
                Console.WriteLine("PASS HTTP must-change account redirected to /ChangePassword: "+path);
            }
            using(var post=await client.PostAsync("/Dashboard/hr-manager/add-employee",new FormUrlEncodedContent(new Dictionary<string,string>{{"Input.Employment.FullName","x"}})))
            {
                if(post.StatusCode!=HttpStatusCode.Forbidden)throw new Exception($"Must-change POST was not refused: HTTP {(int)post.StatusCode}");
                Console.WriteLine("PASS HTTP must-change POST to a dashboard handler refused (403)");
            }
            using(var css=await client.GetAsync("/css/auth.css"))
            {
                if(css.StatusCode!=HttpStatusCode.OK)throw new Exception("Static file blocked for must-change account.");
                Console.WriteLine("PASS HTTP must-change account still loads static files");
            }
            string html;
            using(var page=await client.GetAsync("/ChangePassword?returnUrl=%2FDashboard%2Femployee"))
            {
                html=await page.Content.ReadAsStringAsync();
                if(page.StatusCode!=HttpStatusCode.OK||!html.Contains("Choose your own password")||html.Contains("dashboard-shell"))throw new Exception($"Change password page unavailable: HTTP {(int)page.StatusCode}");
                Console.WriteLine("PASS HTTP /ChangePassword renders the forced-change form");
            }
            var token=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            if(string.IsNullOrEmpty(token))throw new Exception("Change password form has no anti-forgery token.");
            using(var noToken=await client.PostAsync("/ChangePassword",new FormUrlEncodedContent(new Dictionary<string,string>{{"CurrentPassword","x"},{"NewPassword","x"},{"ConfirmPassword","x"}})))
            {
                if(noToken.StatusCode!=HttpStatusCode.BadRequest)throw new Exception($"Change password POST without anti-forgery accepted: HTTP {(int)noToken.StatusCode}");
                Console.WriteLine("PASS HTTP change password POST without anti-forgery token rejected");
            }
            var strong="Rb-Http-"+Guid.NewGuid().ToString("N")[..8]+"aA1!";
            using(var wrong=await client.PostAsync("/ChangePassword",new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",token},{"CurrentPassword","Wrong-Password-123!"},{"NewPassword",strong},{"ConfirmPassword",strong}})))
            {
                var body=await wrong.Content.ReadAsStringAsync();
                if(wrong.StatusCode!=HttpStatusCode.OK||!body.Contains(WebUtility.HtmlEncode(PasswordChangeService.WrongCurrentMessage)))throw new Exception($"Wrong current password not reported: HTTP {(int)wrong.StatusCode}");
                Console.WriteLine("PASS HTTP change password with a wrong current password is refused inline");
            }
            if(await db.Users.Where(u=>u.Id==testUserId).Select(u=>u.MustChangePassword).SingleAsync()!=true)throw new Exception("Refused change cleared the flag.");
            using(var logoutGet=await client.GetAsync("/Logout"))
            {
                if(logoutGet.StatusCode!=HttpStatusCode.Redirect||logoutGet.Headers.Location?.OriginalString.Contains("/ChangePassword")==true)throw new Exception($"Logout GET blocked: HTTP {(int)logoutGet.StatusCode} {logoutGet.Headers.Location}");
                Console.WriteLine("PASS HTTP must-change account reaches Logout (GET)");
            }
            using(var logout=await client.PostAsync("/Logout",new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",token}})))
            {
                if(logout.StatusCode!=HttpStatusCode.Redirect||logout.Headers.Location?.OriginalString!="/Login")throw new Exception($"Logout POST failed: HTTP {(int)logout.StatusCode} {logout.Headers.Location}");
                Console.WriteLine("PASS HTTP must-change account can sign out (POST /Logout)");
            }
            handler.Dispose();
        }
        catch(Exception ex)
        {
            checkFailure=ex;
            throw;
        }
        finally
        {
            try
            {
                db.ChangeTracker.Clear();
                await db.UserRoles.Where(r=>r.UserId==testUserId).ExecuteDeleteAsync();
                var removed=await db.Users.Where(u=>u.Id==testUserId).ExecuteDeleteAsync();
                if(removed!=1||await db.Users.AnyAsync(u=>u.Id==testUserId))throw new Exception("The HTTP test login could not be removed; delete user "+testUserId+" manually.");
                Console.WriteLine("PASS HTTP test login removed");
            }
            catch(Exception cleanupFailure) when(checkFailure!=null)
            {
                // Keep the original check failure as the thrown exception; report the cleanup
                // problem separately (the next run's sweep removes the leftover login).
                Console.Error.WriteLine($"FAIL HTTP test login cleanup (user {testUserId}): {cleanupFailure.GetType().Name}: {cleanupFailure.Message}");
            }
        }
    }

    static async Task AddEmployeeChecks(HttpClient client,AddEmployeeAccessService accessRule,ClaimsPrincipal principal,string slug)
    {
        // The expectation comes from the page's own access rule (system accounts by current
        // membership only; everyone else Create + View sensitive on a non-SELF/TEAM module), never a re-derived copy.
        var allowed=(await accessRule.ResolveAsync(principal,CancellationToken.None)).Allowed;
        var path=$"/Dashboard/{slug}/add-employee";
        using var page=await client.GetAsync(path);
        if(!allowed)
        {
            if(page.StatusCode!=HttpStatusCode.Redirect&&page.StatusCode!=HttpStatusCode.Forbidden)throw new Exception("Add Employee reached without create + sensitive rights: "+path);
            Console.WriteLine("PASS add-employee denied: "+path);
            return;
        }
        if(page.StatusCode!=HttpStatusCode.OK)throw new Exception($"Add Employee HTTP {(int)page.StatusCode}: {path}");
        var html=await page.Content.ReadAsStringAsync();
        if(!html.Contains("dashboard-shell"))throw new Exception("Dashboard layout absent: "+path);
        Console.WriteLine("PASS HTTP add-employee page: "+path);
        // Login account card: mandatory hidden create flag, group dropdown without the
        // system-account groups, and no readable password field.
        var groupSelect=Regex.Match(html,"<select[^>]*name=\"Input.LoginAccount.UserGroupId\"[^>]*>(.*?)</select>",RegexOptions.Singleline);
        var create=Regex.Match(html,"<input[^>]*name=\"Input.LoginAccount.CreateLogin\"[^>]*>").Value;
        if(!html.Contains("id=\"login-account\"")||!groupSelect.Success||!create.Contains("type=\"hidden\"")
            ||!Regex.IsMatch(create,"value=\"true\"",RegexOptions.IgnoreCase)||html.Contains("type=\"password\""))
            throw new Exception("Add Employee mandatory login account card is missing or exposing a password field: "+path);
        var offered=Regex.Matches(groupSelect.Groups[1].Value,"value=\"(\\d+)\"").Select(m=>long.Parse(m.Groups[1].Value)).ToHashSet();
        if(offered.Overlaps(SystemGroupIds))throw new Exception("Add Employee offers a system-account group: "+path);
        Console.WriteLine($"PASS HTTP add-employee mandatory login card; {offered.Count} grantable group(s), no system-account group: "+path);
        var antiforgery=Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var submission=Regex.Match(html,"name=\"SubmissionToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        if(string.IsNullOrEmpty(antiforgery)||string.IsNullOrEmpty(submission))throw new Exception("Add Employee form is missing its anti-forgery or submission token.");
        var fields=new Dictionary<string,string>{{"__RequestVerificationToken",WebUtility.HtmlDecode(antiforgery)},{"SubmissionToken",submission},{"Input.Employment.FullName",""}};
        using(var invalid=await client.PostAsync(path,new FormUrlEncodedContent(fields)))
        {
            var invalidHtml=await invalid.Content.ReadAsStringAsync();
            if(invalid.StatusCode!=HttpStatusCode.OK||!invalidHtml.Contains("validation-summary-errors"))throw new Exception("Invalid Add Employee form did not return inline validation.");
            Console.WriteLine("PASS HTTP invalid add-employee POST returns inline validation (no record saved)");
        }
        fields.Remove("__RequestVerificationToken");
        using var csrf=await client.PostAsync(path,new FormUrlEncodedContent(fields));
        if(csrf.StatusCode!=HttpStatusCode.BadRequest)throw new Exception("Add Employee POST without anti-forgery token was not rejected.");
        Console.WriteLine("PASS HTTP add-employee missing anti-forgery token rejected");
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
