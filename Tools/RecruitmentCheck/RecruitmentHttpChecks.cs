using System.Net;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using System.Text.Json;

internal static class RecruitmentHttpChecks
{
    public static async Task RunAsync(HrmsDbContext db,IConfiguration config,string baseUrl,bool allModules=false)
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
            var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,member.UserId.ToString()),new(ClaimTypes.Role,member.Role.RoleCode),new(ClaimTypes.Email,member.User.Email),SessionStamp.ClaimFor(member.User.PasswordChangedAt)};
            claims.AddRange(CompanyClaims.Build(company,companies.Count>1));
            var ticket=new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims,"Cookies")),new AuthenticationProperties{IssuedUtc=DateTimeOffset.UtcNow,ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(5)},"Cookies");
            using var handler=new HttpClientHandler{AllowAutoRedirect=false,CookieContainer=new CookieContainer()};
            handler.CookieContainer.Add(endpoint,new Cookie("HRMS.Auth",new TicketDataFormat(protection).Protect(ticket),"/"));
            using var client=new HttpClient(handler){BaseAddress=endpoint};
            if(allModules)
            {
                var modules=await db.Modules.AsNoTracking().Where(m=>m.IsActive&&m.DeletedAt==null&&m.RouteSlug!=null).OrderBy(m=>m.Id).Select(m=>m.RouteSlug).ToListAsync();
                var succeeded=0;var unavailable=0;
                foreach(var module in modules)
                {
                    var path=$"/Dashboard/system-developer/module/{module}";
                    for(var hop=0;hop<5;hop++)
                    {
                        using var response=await client.GetAsync(path);
                        if(response.StatusCode is HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                        {
                            var location=response.Headers.Location;
                            if(location==null)throw new Exception("Redirect has no target: "+path);
                            var next=location.IsAbsoluteUri?location:new Uri(endpoint,location);
                            if(next.Authority!=endpoint.Authority)throw new Exception("Module redirects outside the local application: "+module);
                            path=next.PathAndQuery;continue;
                        }
                        if(response.StatusCode==HttpStatusCode.OK){succeeded++;break;}
                        if(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                        {unavailable++;Console.WriteLine($"NOTICE Scoped/unavailable module {module}, company {company.Id}: HTTP {(int)response.StatusCode}");break;}
                        throw new Exception($"Module {module}, company {company.Id}: HTTP {(int)response.StatusCode}");
                    }
                }
                Console.WriteLine($"PASS Module-route smoke check company {company.Id}: {succeeded} rendered, {unavailable} scoped/unavailable");
                continue;
            }
            foreach(var section in new[]{"job-vacancies","candidates-applicants","employee-fill-up-forms","interviews","job-offers","recruitment-records"})
            {
                var pipelineBody=await Page(client,$"/Dashboard/system-developer/recruitment/{section}");
                foreach(var view in new[]{"active","history","archived","all"})
                {
                    var archivePage=await Page(client,$"/Dashboard/system-developer/recruitment/{section}?RecordView={view}&VacancyTab=all");
                    if(!archivePage.Contains("Recruitment record visibility")||!archivePage.Contains("recruitment-archive.js"))throw new Exception("Archive/history controls are missing: "+section);
                }
                if(section=="job-vacancies"&&(pipelineBody.Contains("Hiring decisions")||pipelineBody.Contains("Onboarding tasks")||pipelineBody.Contains("Email delivery")))throw new Exception("Supporting tools leaked into the five-stage recruitment navigation.");
                var tabStart=pipelineBody.IndexOf("<nav class=\"recruitment-tabs\"",StringComparison.Ordinal);
                var tabs=tabStart>=0?pipelineBody[tabStart..]:"";
                if(section=="job-vacancies"&&(!tabs.Contains("Requisitions")||tabs.IndexOf("Requisitions",StringComparison.Ordinal)>tabs.IndexOf("Job vacancies",StringComparison.Ordinal)))throw new Exception("Requisitions is not the first Recruitment Management tab.");
                if(section is not ("recruitment-records" or "employee-fill-up-forms"))
                {
                    var formPath=$"/Dashboard/system-developer/recruitment/{section}?mode=add";
                    var form=await Page(client,formPath);
                    if(section=="job-vacancies")
                    {
                        var token=System.Text.RegularExpressions.Regex.Match(form,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
                        var position=await db.Positions.AsNoTracking().Where(p=>p.CompanyId==company.Id&&p.IsActive&&p.DeletedAt==null).Select(p=>(long?)p.Id).FirstOrDefaultAsync();
                        if(position.HasValue)
                        {
                            using var response=await client.PostAsync(formPath,new FormUrlEncodedContent(new Dictionary<string,string>
                            { ["__RequestVerificationToken"]=WebUtility.HtmlDecode(token),["Input.Title"]="Merge verification (unsaved)",["Input.Status"]="DRAFT",
                              ["Input.Openings"]="1",["Input.PositionId"]=position.Value.ToString(),["Input.OpeningDate"]=DateTime.UtcNow.ToString("yyyy-MM-dd") }));
                            var validationBody=await response.Content.ReadAsStringAsync();
                            if(response.StatusCode!=HttpStatusCode.OK||!validationBody.Contains("Select an approved hiring requisition before creating a vacancy."))
                            {
                                var summary=System.Text.RegularExpressions.Regex.Match(validationBody,"<div[^>]*validation-summary[\\s\\S]*?</div>").Value;
                                throw new Exception("Vacancy POST did not reach its requisition business rule: HTTP "+(int)response.StatusCode+" "+System.Text.RegularExpressions.Regex.Replace(summary,"<[^>]+>"," "));
                            }
                            Console.WriteLine("PASS Vacancy form binding reaches business validation without unrelated Name/Notes errors");
                        }
                    }
                }
                if(section=="candidates-applicants"&&(!pipelineBody.Contains("candidate-stats-grid")||!pipelineBody.Contains("All vacancies")||!pipelineBody.Contains("Applied from")))throw new Exception("Candidate screening workspace filters or status summary did not render.");
            }
            var requisitions=await Page(client,"/Dashboard/system-developer/recruitment-workflow/requisitions");
            foreach(var view in new[]{"active","history","archived","all"})
                await Page(client,$"/Dashboard/system-developer/recruitment-workflow/requisitions?RecordView={view}&Tab=all");
            var newRequisition=await Page(client,"/Dashboard/system-developer/recruitment-workflow/requisitions?mode=add");
            if(!newRequisition.Contains("Final approver · Super Admin")||!requisitions.Contains("Job vacancies")||!requisitions.Contains("+ New requisition"))throw new Exception("Requisition creation, approval or Recruitment Management navigation is incomplete.");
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
            // Exercise the real authorized binary endpoint without exposing document bytes.
            var documents=await db.Set<ApplicantDocument>().AsNoTracking().Where(d=>d.DeletedAt==null
                &&db.Set<JobApplication>().Any(a=>a.Id==d.ApplicationId&&a.AppliedCompanyId==company.Id&&a.DeletedAt==null)
                &&db.Set<RecruitmentStoredFile>().Any(f=>f.FileKey==d.FileObjectKey)).Take(10).ToListAsync();
            foreach(var document in documents)
            {
                using var download=await client.GetAsync($"/Dashboard/recruitment-document/{document.Id}");
                if(download.StatusCode==HttpStatusCode.Conflict)
                {
                    Console.WriteLine("NOTICE Existing document "+document.Id+" fails its stored checksum; correctly blocked, not modified.");
                    continue;
                }
                if(download.StatusCode!=HttpStatusCode.OK||download.Content.Headers.ContentDisposition?.DispositionType!="attachment")
                    throw new Exception($"Authorized document download failed: HTTP {(int)download.StatusCode}.");
                var bytes=await download.Content.ReadAsByteArrayAsync();
                if(!string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),document.Checksum,StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Downloaded document checksum does not match its stored record.");
                using var preview=await client.GetAsync($"/Dashboard/recruitment-document/{document.Id}?inline=true");
                if(preview.StatusCode!=HttpStatusCode.OK)throw new Exception("Document preview request failed.");
                var inline=download.Content.Headers.ContentType?.MediaType is "application/pdf" or "image/jpeg" or "image/png";
                if(preview.Content.Headers.ContentDisposition?.DispositionType!=(inline?"inline":"attachment"))throw new Exception("Unsafe or missing document content disposition.");
                Console.WriteLine("PASS Authorized document download, checksum and safe preview (company "+company.Id+")");
            }
            var application=await db.Set<JobApplication>().AsNoTracking().Where(a=>a.AppliedCompanyId==company.Id&&a.DeletedAt==null).Select(a=>(long?)a.Id).FirstOrDefaultAsync();
            if(application.HasValue)await VerifyFreshDocuments(db,config,client,endpoint,application.Value,member.UserId);
            Console.WriteLine("PASS Recruitment pages render for assigned company "+company.Id);
        }
        var hr=await db.UserRoles.Include(r=>r.User).Include(r=>r.Role).FirstOrDefaultAsync(r=>r.Role.RoleCode=="HR_MANAGER"&&r.User.IsActive&&r.User.DeletedAt==null);
        if(hr!=null)
        {
            var assigned=(await new CompanyContextService(db).GetAllowedAsync(hr.UserId)).FirstOrDefault();
            if(assigned!=null)
            {
                var claims=new List<Claim>{new(ClaimTypes.NameIdentifier,hr.UserId.ToString()),new(ClaimTypes.Role,hr.Role.RoleCode),new(ClaimTypes.Email,hr.User.Email),SessionStamp.ClaimFor(hr.User.PasswordChangedAt)};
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
        foreach(var route in new[]{"VerifyApplication","ApplicationStatus"})
        {
            using var invalid=await anonymous.GetAsync($"/Recruitment/{route}?token=invalid");
            if(invalid.StatusCode!=HttpStatusCode.OK||invalid.Headers.CacheControl?.NoStore!=true)throw new Exception("Public email verification/status privacy headers failed.");
            var invalidBody=await invalid.Content.ReadAsStringAsync();
            if(!invalidBody.Contains("invalid, expired")||invalidBody.Contains("<form"))throw new Exception("Invalid token exposed private data or a continuation form.");
            using var unsafePost=await anonymous.PostAsync($"/Recruitment/{route}?token=invalid",new FormUrlEncodedContent([]));
            if(unsafePost.StatusCode!=HttpStatusCode.BadRequest)throw new Exception("Email verification/status antiforgery failed.");
        }

        using var careersResponse = await anonymous.GetAsync("/careers");
        if (careersResponse.StatusCode != HttpStatusCode.OK)
            throw new Exception($"Public careers portal page check failed: HTTP {(int)careersResponse.StatusCode}");
        var careersHtml = await careersResponse.Content.ReadAsStringAsync();
        if (!careersHtml.Contains("Careers") && !careersHtml.Contains("Openings"))
            throw new Exception("Public careers portal HTML did not contain expected content.");

        using var robotsResponse = await anonymous.GetAsync("/robots.txt");
        if (robotsResponse.StatusCode != HttpStatusCode.OK)
            throw new Exception($"Robots.txt check failed: HTTP {(int)robotsResponse.StatusCode}");
        var robotsContent = await robotsResponse.Content.ReadAsStringAsync();
        if (!robotsContent.Contains("Allow: /careers") || !robotsContent.Contains("Disallow: /Dashboard"))
            throw new Exception("Robots.txt did not contain expected Allow/Disallow directives.");

        using var sitemapResponse = await anonymous.GetAsync("/sitemap.xml");
        if (sitemapResponse.StatusCode != HttpStatusCode.OK)
            throw new Exception($"Sitemap.xml check failed: HTTP {(int)sitemapResponse.StatusCode}");

        using var missingJob = await anonymous.GetAsync("/careers/nonexistent-company-slug-xyz/nonexistent-job-slug-xyz");
        if (missingJob.StatusCode != HttpStatusCode.NotFound)
            throw new Exception($"Unlisted job did not return 404: HTTP {(int)missingJob.StatusCode}");

        Console.WriteLine("PASS Public career portal: /careers, /robots.txt, /sitemap.xml, and 404 on unlisted slugs");
        Console.WriteLine("PASS Public application/invitation access, no-store and antiforgery validation");
    }
    private static async Task VerifyFreshDocuments(HrmsDbContext db,IConfiguration config,HttpClient client,Uri endpoint,long application,long actor)
    {
        // Only these uniquely keyed temporary fixtures are removed; existing records are never changed.
        var folder=Directory.CreateTempSubdirectory("hrms-http-document-test-").FullName;
        var options=new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(config.GetConnectionString("HRMS")).Options;
        var localConfig=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Recruitment:Files:Path"]=folder}).Build();
        var storage=new LocalRecruitmentFileStorage(new TestEnvironment { ContentRootPath=folder },localConfig,new FixtureScanner(),options);
        var serverStorage=new LocalRecruitmentFileStorage(new TestEnvironment { ContentRootPath=Directory.GetCurrentDirectory() },config,new FixtureScanner(),options);
        var docx=new MemoryStream();
        using(var zip=new System.IO.Compression.ZipArchive(docx,System.IO.Compression.ZipArchiveMode.Create,true))
        {
            using(var writer=new StreamWriter(zip.CreateEntry("[Content_Types].xml").Open()))writer.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
            using(var writer=new StreamWriter(zip.CreateEntry("word/document.xml").Open()))writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"/>");
        }
        try
        {
            foreach(var item in new[]{("verification.pdf","application/pdf","%PDF-1.4\nHRMS merge verification\n%%EOF"u8.ToArray()),
                ("verification.docx","application/vnd.openxmlformats-officedocument.wordprocessingml.document",docx.ToArray())})
            {
                var file=new FormFile(new MemoryStream(item.Item3),0,item.Item3.Length,"CV",item.Item1){Headers=new HeaderDictionary(),ContentType=item.Item2};
                var stored=await storage.StoreAsync(file,CancellationToken.None);
                var document=new ApplicantDocument{ApplicationId=application,FileObjectKey=stored.Key,Checksum=stored.Checksum,
                    Metadata=JsonSerializer.Serialize(new{kind="SUPPORTING",fileName=stored.Name,contentType=stored.ContentType,scan=stored.Scan}),
                    UploadedAt=DateTimeOffset.UtcNow,CreatedAt=DateTimeOffset.UtcNow,CreatedBy=actor};
                try
                {
                    db.Add(document);await db.SaveChangesAsync();
                    using var download=await client.GetAsync($"/Dashboard/recruitment-document/{document.Id}");
                    var bytes=await download.Content.ReadAsByteArrayAsync();
                    if(download.StatusCode!=HttpStatusCode.OK||!bytes.SequenceEqual(item.Item3)||download.Content.Headers.ContentDisposition?.DispositionType!="attachment")
                        throw new Exception("Fresh shared document download failed: "+item.Item1+" HTTP "+(int)download.StatusCode);
                    using var preview=await client.GetAsync($"/Dashboard/recruitment-document/{document.Id}?inline=true");
                    if(preview.StatusCode!=HttpStatusCode.OK||preview.Content.Headers.ContentDisposition?.DispositionType!=(item.Item2=="application/pdf"?"inline":"attachment"))
                        throw new Exception("Fresh document preview disposition failed.");
                    using var anonymous=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=endpoint};
                    using var denied=await anonymous.GetAsync($"/Dashboard/recruitment-document/{document.Id}");
                    if(denied.StatusCode!=HttpStatusCode.Found)throw new Exception("Anonymous document download was not denied.");
                    Console.WriteLine("PASS Fresh "+item.Item1+": shared-cache recovery, authorized download, safe preview and anonymous denial");
                }
                finally
                {
                    if(document.Id>0)
                    {
                        await db.AuditLogs.Where(a=>a.EntityType=="Applicant document"&&a.EntityId==document.Id).ExecuteDeleteAsync();
                        await db.Set<ApplicantDocument>().Where(d=>d.Id==document.Id&&d.FileObjectKey==stored.Key).ExecuteDeleteAsync();
                        db.Entry(document).State=EntityState.Detached;
                    }
                    storage.RemoveUncommitted(stored.Key);serverStorage.RemoveUncommitted(stored.Key);
                }
            }
        }
        finally{Directory.Delete(folder,true);}
    }
    private sealed class FixtureScanner:IRecruitmentFileScanner
    { public Task<bool> IsCleanAsync(string path,CancellationToken ct)=>Task.FromResult(true); }
    private sealed class TestEnvironment:IWebHostEnvironment
    {
        public string EnvironmentName { get; set; }="Development";
        public string ApplicationName { get; set; }="HRMS.MergeChecks";
        public string ContentRootPath { get; set; }="";
        public IFileProvider ContentRootFileProvider { get; set; }=new NullFileProvider();
        public string WebRootPath { get; set; }="";
        public IFileProvider WebRootFileProvider { get; set; }=new NullFileProvider();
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
