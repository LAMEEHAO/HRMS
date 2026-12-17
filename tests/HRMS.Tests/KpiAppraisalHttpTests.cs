using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    private sealed record KpiWebIdentity(KpiScenario Scenario);
    // Test-only authentication. Never registered by the application or against HRMS.
    private sealed class KpiAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder,KpiWebIdentity identity)
        :AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var role=Request.Headers["X-Kpi-Actor"].FirstOrDefault()??Request.Query["testActor"].FirstOrDefault()??Request.Cookies["KpiFixtureActor"]??"hr";
            if(role=="anonymous") return Task.FromResult(AuthenticateResult.NoResult());
            if(Request.Query.ContainsKey("testActor"))Response.Cookies.Append("KpiFixtureActor",role,new(){HttpOnly=true,SameSite=SameSiteMode.Strict});
            var s=identity.Scenario;var user=role=="employee"?s.EmployeeUser:role=="manager"?s.ManagerUser:s.HrUser;var employee=role=="employee"?s.Employee:role=="manager"?s.Manager:s.Hr;
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([
                new(ClaimTypes.NameIdentifier,user.ToString()),new(ClaimTypes.Role,"KPI_TESTER"),new(ClaimTypes.Email,"fictional-kpi@example.invalid"),new(CompanyClaims.CompanyId,s.Company.ToString()),new(CompanyClaims.CompanyName,"Fictional KPI test company"),new(CompanyClaims.CompanyCode,"QA"),new("employee_id",employee.ToString())],Scheme.Name)),Scheme.Name)));
        }
    }
    private sealed class KpiTheme(IHttpContextAccessor http):ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken ct=default)=>Task.FromResult(SystemThemes.Normalize(http.HttpContext?.Request.Query["theme"].FirstOrDefault()??"blue"));
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken ct=default)=>Task.FromResult(new SystemThemeState(SystemThemes.Normalize(http.HttpContext?.Request.Query["theme"].FirstOrDefault()??"blue"),SystemThemes.DefaultCustomColor));
        public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken ct = default) => GetThemeStateAsync(ct);
        public Task SetCompanyThemeAsync(long companyId, string theme,string? color,long? user,CancellationToken ct=default)=>throw new NotSupportedException();
    }
    [Fact]
    public async Task Kpi_Razor_pages_render_all_initial_routes_and_enforce_CSRF_role_scope_and_post_validation()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);var root=ModuleAuditNavigationMigrationTests.Root();
        long corporateId;
        long siteId;
        await using (var db = fixture.NewScopedContext(s.Company))
        {
            var service = KpiService(db, s.HrUser, s.Company, out _);
            corporateId = await service.ExecuteAsync("corporate-kpi", "save-objective", new()
            {
                CycleId = ids.Cycle, EmployeeId = s.Hr, Name = "Fictional corporate turnaround",
                Direction = "LOWER", Target = 10, Weight = 100, DueDate = Today.AddDays(20)
            });
            var corporate = await db.Set<HrmsLogin.Models.AppraisalGoal>().AsNoTracking().SingleAsync(goal => goal.Id == corporateId);
            await service.ExecuteAsync("corporate-kpi", "publish-objective", new()
            {
                Id = corporateId, CycleId = ids.Cycle, EmployeeId = s.Hr,
                Version = Convert.ToBase64String(corporate.RowVersion), Reason = "Fictional KPI approved"
            });
            var branch = new HrmsLogin.Models.BranchSite
            {
                CompanyId = s.Company, SiteCode = "TEST", SiteName = "Fictional site", IsActive = true
            };
            db.Add(branch);
            await db.SaveChangesAsync();
            siteId = await service.ExecuteAsync("site-operational-kpi", "save-objective", new()
            {
                CycleId = ids.Cycle, EmployeeId = s.Hr, Name = "Fictional linked site turnaround",
                BranchId = branch.Id, ParentVersionId = corporate.CurrentVersionId, Direction = "LOWER",
                Target = 8, Weight = 100, DueDate = Today.AddDays(19)
            });
            var site = await service.ObjectiveDetailAsync("site-operational-kpi", siteId, default);
            await service.ExecuteAsync("site-operational-kpi", "publish-objective", new() { Id = siteId, CycleId = ids.Cycle, EmployeeId = s.Hr, BranchId = branch.Id, Version = Convert.ToBase64String(site.Goal.RowVersion), Reason = "Publish site baseline" });
            site = await service.ObjectiveDetailAsync("site-operational-kpi", siteId, default);
            await service.ExecuteAsync("site-operational-kpi", "objective-progress", new() { Id = siteId, CycleId = ids.Cycle, EmployeeId = s.Hr, BranchId = branch.Id, Version = Convert.ToBase64String(site.Goal.RowVersion), Actual = 9 });
            site = await service.ObjectiveDetailAsync("site-operational-kpi", siteId, default);
            await service.ExecuteAsync("site-operational-kpi", "save-objective", new() { Id = siteId, CycleId = ids.Cycle, EmployeeId = s.Hr, BranchId = branch.Id, Version = Convert.ToBase64String(site.Goal.RowVersion), Name = "Fictional site revised draft", Direction = "LOWER", Target = 10, Weight = 100, DueDate = Today.AddDays(19) });
            // Put the original site beyond the old 200-row editor lookup.
            var newerGoals = Enumerable.Range(0, 201).Select(n => new HrmsLogin.Models.AppraisalGoal { CompanyId = s.Company, CycleId = ids.Cycle, Kind = "SITE", OwnerEmployeeId = s.Hr, BranchId = branch.Id, CreatedAt = DateTimeOffset.UtcNow.AddMinutes(1) }).ToList();
            db.AddRange(newerGoals); await db.SaveChangesAsync();
            var newerVersions = newerGoals.Select((goal,n) => new HrmsLogin.Models.AppraisalGoalVersion { GoalId = goal.Id, VersionNo = 1, Title = $"Fictional site backlog {n}", Target = 10, Weight = 100, DueDate = Today.AddDays(19) }).ToList();
            db.AddRange(newerVersions); await db.SaveChangesAsync();
            for (var n = 0; n < newerGoals.Count; n++) newerGoals[n].CurrentVersionId = newerVersions[n].Id;
            await db.SaveChangesAsync();
        }
        var hold=int.TryParse(Environment.GetEnvironmentVariable("HRMS_KPI_BROWSER_HOLD_SECONDS"),out var seconds)?Math.Clamp(seconds,0,1200):0;
        Environment.SetEnvironmentVariable("DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE","false");
        var b=WebApplication.CreateBuilder(new WebApplicationOptions{ApplicationName=typeof(AppraisalsModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development"});
        b.Logging.ClearProviders();b.Configuration["KpiAppraisal:Enabled"]="true";b.WebHost.UseUrls(hold>0?"http://127.0.0.1:5198":"http://127.0.0.1:0");
        b.Services.AddSingleton(new KpiWebIdentity(s));b.Services.AddAuthentication("KpiTest").AddScheme<AuthenticationSchemeOptions,KpiAuthentication>("KpiTest",_=>{});b.Services.AddAuthorization();b.Services.AddHttpContextAccessor();b.Services.AddSignalR();b.Services.AddScoped<NotificationAccess>();b.Services.AddScoped<NotificationInbox>();
        b.Services.AddTestLocalization();
        b.Services.AddRazorPages().AddApplicationPart(typeof(AppraisalsModel).Assembly);
        b.Services.AddScoped(sp=>fixture.NewScopedContext(s.Company,sp.GetRequiredService<IHttpContextAccessor>()));
        b.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();b.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();b.Services.AddSingleton<ISystemThemeService,KpiTheme>();
        b.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();b.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();b.Services.AddScoped<ICompanyContextService,CompanyContextService>();b.Services.AddScoped<ISystemParameterService,SystemParameterService>();
        b.Services.AddScoped<INavigationPermissionService>(sp=>Navigation(sp.GetRequiredService<HrmsDbContext>(),sp.GetRequiredService<IHttpContextAccessor>()));b.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();b.Services.AddScoped<AppraisalAuthorization>();b.Services.AddScoped<AppraisalService>();b.Services.AddScoped<FeedbackService>();
        b.Services.AddScoped<AuditTrailReadService>();
        await using var host=b.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.MapRazorPages();host.MapHub<NotificationHub>("/notifications/hub");
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){BaseAddress=new Uri(host.Urls.Single())};
            const string role="kpi-tester";
            var rootPath="/Dashboard/"+role+"/appraisal/";
            foreach(var slug in AppraisalAuthorization.Slugs)
            {
                var response = await client.GetAsync(rootPath + slug);
                if (slug is "my-scorecard" or "team-scorecards")
                {
                    Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                    Assert.Equal(rootPath + (slug == "my-scorecard" ? "my-appraisal" : "team-appraisals"),
                        response.Headers.Location?.ToString());
                    response = await client.GetAsync(response.Headers.Location);
                }
                var html = await response.Content.ReadAsStringAsync();
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"{slug}: {response.StatusCode}\n{html}");
                Assert.Contains("appraisals.css", html);
                Assert.True(response.Headers.CacheControl!.NoStore);
            }
            var strategyPath = rootPath + "corporate-kpi";
            var strategy = await client.GetStringAsync(strategyPath);
            Assert.Contains("Fictional corporate turnaround", strategy);
            Assert.Contains("Fictional linked site turnaround", strategy);
            var selectedCycleStrategy = await client.GetStringAsync(strategyPath + $"?CycleFilter={ids.Cycle}");
            Assert.Contains("Published KPI counts for the selected cycle", selectedCycleStrategy);
            var oldSite = await client.GetStringAsync(rootPath + $"site-operational-kpi?Mode=objective&Id={siteId}&CycleFilter={ids.Cycle}");
            Assert.Contains("Fictional site revised draft", oldSite);
            Assert.Contains("Recorded progress still uses published", oldSite);
            Assert.Contains("target 8", oldSite);
            var combined = await client.GetStringAsync(rootPath + "my-appraisal");
            Assert.Contains("My reviews", combined); Assert.Contains("Self assessment", combined);
            var combinedTeam = await client.GetStringAsync(rootPath + "team-appraisals");
            Assert.Contains("My assignments", combinedTeam); Assert.Contains("Review tasks", combinedTeam);
            var allCycles = await client.GetStringAsync(strategyPath + "?CycleFilter=0");
            Assert.Contains("id=\"corporate-kpi-cycle\"", allCycles);
            Assert.DoesNotContain("Choose review cycle", allCycles);
            Assert.DoesNotContain("id=\"corporate-score-title\"", allCycles);
            Assert.Equal("1 day", CorporateKpiDisplay.Value(1, "days"));
            Assert.Equal("90%", CorporateKpiDisplay.Value(90, "%"));
            Assert.Equal("86.123456", CorporateKpiDisplay.Input(86.123456m));
            var cycleStrategy = await client.GetStringAsync(strategyPath + $"?CycleFilter={ids.Cycle}&Search=no-matching-kpi");
            Assert.Contains("Missing actual", cycleStrategy);
            Assert.Contains("Company score", cycleStrategy);
            Assert.Contains("No KPIs match your filters", cycleStrategy);
            Assert.Contains("Fictional corporate turnaround", await client.GetStringAsync(strategyPath + "?Mode=table"));
            var oldObjective = await client.GetAsync(strategyPath + $"?Mode=objective&Id={corporateId}&CycleFilter=0");
            Assert.Equal(HttpStatusCode.Redirect, oldObjective.StatusCode);
            Assert.Contains("edit=1",oldObjective.Headers.Location!.ToString());
            var objective = await client.GetStringAsync(oldObjective.Headers.Location);
            Assert.Contains("Fictional corporate turnaround", objective);
            Assert.Contains("data-kpi-editor", objective);
            Assert.Contains("Measurement &amp; scoring", objective);
            await using (var grants = fixture.NewScopedContext(s.Company))
            {
                var siteModule = await grants.Modules.SingleAsync(module => module.RouteSlug == "site-operational-kpi");
                var permission = grants.RoleModulePermissions.Where(item => item.ModuleId == siteModule.Id && item.RoleId == s.Role && item.CompanyId == s.Company);
                await permission.ExecuteUpdateAsync(update => update.SetProperty(item => item.CanView, false));
                try
                {
                    var restricted = await client.GetStringAsync(strategyPath);
                    Assert.Contains("Fictional corporate turnaround", restricted);
                    Assert.DoesNotContain("Fictional linked site turnaround", restricted);
                }
                finally { await permission.ExecuteUpdateAsync(update => update.SetProperty(item => item.CanView, true)); }
            }
            await using (var grants = fixture.NewScopedContext(s.Company))
            {
                var module = await grants.Modules.SingleAsync(item => item.RouteSlug == "corporate-kpi");
                var permissions = grants.RoleModulePermissions.Where(item => item.ModuleId == module.Id && item.RoleId == s.Role && item.CompanyId == s.Company);
                await permissions.ExecuteUpdateAsync(update => update.SetProperty(item => item.CanEdit, false)
                    .SetProperty(item => item.CanCreate, false).SetProperty(item => item.CanApprove, false));
                try
                {
                    var readOnly = await client.GetStringAsync(strategyPath);
                    Assert.Contains("Fictional corporate turnaround", readOnly);
                    Assert.DoesNotContain(">Add KPI<", readOnly);
                    Assert.DoesNotContain("value=\"archive-objective\"", readOnly);
                    Assert.DoesNotContain("value=\"objective-progress\"", readOnly);
                }
                finally
                {
                    await permissions.ExecuteUpdateAsync(update => update.SetProperty(item => item.CanEdit, true)
                        .SetProperty(item => item.CanCreate, true).SetProperty(item => item.CanApprove, true));
                }
            }
            foreach(var mode in new[]{"template","templates","cycle"}){var r=await client.GetAsync(rootPath+"appraisal-cycles?Mode="+mode);Assert.Equal(HttpStatusCode.OK,r.StatusCode);}
            using (var list = new HttpRequestMessage(HttpMethod.Get, rootPath + "my-appraisal"))
            {
                list.Headers.Add("X-Kpi-Actor", "employee");
                var response = await client.SendAsync(list);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var html = await response.Content.ReadAsStringAsync();
                Assert.Contains("aria-current=\"step\"", html);
                Assert.Contains("Fictional annual cycle", html);
            }
            var detailUrl=rootPath+"my-appraisal?Id="+ids.Appraisal+"&Mode=view";
            using(var own=new HttpRequestMessage(HttpMethod.Get,detailUrl)){own.Headers.Add("X-Kpi-Actor","employee");var r=await client.SendAsync(own);var html=await r.Content.ReadAsStringAsync();Assert.True(r.StatusCode==HttpStatusCode.OK,html);Assert.Contains("data-my-review",html);Assert.Contains("Fictional annual cycle",html);Assert.DoesNotContain("Private HR notes",html);}
            // Exercise a real POST with optional empty fields, not only service calls.
            using(var ownForm=new HttpRequestMessage(HttpMethod.Get,detailUrl))
            {
                ownForm.Headers.Add("X-Kpi-Actor","employee");var html=await(await client.SendAsync(ownForm)).Content.ReadAsStringAsync();
                string Hidden(string name)=>WebUtility.HtmlDecode(Regex.Match(html,"name=\""+Regex.Escape(name)+"\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
                await using var lookup=fixture.NewScopedContext(s.Company);var record=await lookup.Set<HrmsLogin.Models.Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);var section=await lookup.Set<HrmsLogin.Models.AppraisalFormSection>().SingleAsync(a=>a.FormVersionId==ids.Template&&a.Kind=="KPI");
                using var post=new HttpRequestMessage(HttpMethod.Post,detailUrl);post.Headers.Add("X-Kpi-Actor","employee");
                post.Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",Hidden("__RequestVerificationToken")},{"operation","save-goal"},{"Input.Id",ids.Appraisal.ToString()},{"Input.Version",Convert.ToBase64String(record.RowVersion)},{"Input.Name","Fictional HTTP goal"},{"Input.SectionId",section.Id.ToString()},{"Input.Direction","HIGHER"},{"Input.Unit",""},{"Input.Target","10"},{"Input.Weight","100"},{"Input.DueDate",Today.AddDays(20).ToString("yyyy-MM-dd")}});
                var response=await client.SendAsync(post);Assert.True(response.StatusCode==HttpStatusCode.Redirect,await response.Content.ReadAsStringAsync());
                Assert.True(await lookup.Set<HrmsLogin.Models.AppraisalGoalVersion>().AnyAsync(g=>g.Title=="Fictional HTTP goal"));
            }
            using(var another=new HttpRequestMessage(HttpMethod.Get,detailUrl)){another.Headers.Add("X-Kpi-Actor","manager");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(another)).StatusCode);}
            var setupPath=rootPath+"appraisal-cycles?Mode=cycle";var setupHtml=await client.GetStringAsync(setupPath);
            string Token(string html)=>WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(Token(setupHtml));Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(setupPath,new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","save-cycle"}}))).StatusCode);
            var invalid=await client.PostAsync(setupPath,new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",Token(setupHtml)},{"operation","save-cycle"},{"Input.Name","Fictional invalid dates"},{"Input.Code","INVALID"}}));
            var invalidHtml=await invalid.Content.ReadAsStringAsync();Assert.Equal(HttpStatusCode.OK,invalid.StatusCode);Assert.Contains("Check the review period",invalidHtml);
            // Complete setup through real Razor form posts, including the user's KPI-only template shape.
            var templatePath=rootPath+"appraisal-cycles?Mode=template";
            async Task<HttpResponseMessage> SetupPost(string url,Dictionary<string,string> fields)
            {
                fields["__RequestVerificationToken"]=Token(await client.GetStringAsync(url));
                var response=await client.PostAsync(url,new FormUrlEncodedContent(fields));
                Assert.True(response.StatusCode==HttpStatusCode.Redirect,await response.Content.ReadAsStringAsync());return response;
            }
            var templateCode="HTTP-"+Guid.NewGuid().ToString("N");
            var saved=await SetupPost(templatePath,new(){{"operation","save-template"},{"Input.Code",templateCode},{"Input.Name","Synthetic saved template"},{"Input.Sections[0].Name","Testing"},{"Input.Sections[0].Kind","KPI"},{"Input.Sections[0].Weight","100"}});
            var savedPage=await client.GetStringAsync(saved.Headers.Location);Assert.Contains("Publish template",savedPage);Assert.Contains("Template draft saved",savedPage);
            await using var setupDb=fixture.NewScopedContext(s.Company);
            var templateId=await (from v in setupDb.Set<HrmsLogin.Models.AppraisalFormVersion>() join f in setupDb.Set<HrmsLogin.Models.AppraisalForm>() on v.AppraisalFormId equals f.Id where f.FormCode==templateCode select v.Id).SingleAsync();
            var version=await setupDb.Set<HrmsLogin.Models.AppraisalFormVersion>().AsNoTracking().SingleAsync(v=>v.Id==templateId);
            await SetupPost(saved.Headers.Location!.ToString(),new(){{"operation","publish-template"},{"Input.Id",templateId.ToString()},{"Input.Version",Convert.ToBase64String(version.RowVersion)},{"Input.Reason","Synthetic publish"}});
            var templateRegister = rootPath + "appraisal-cycles?Mode=templates&Search=" + templateCode;
            var publishedTemplates = await client.GetStringAsync(templateRegister + "&TemplateStatus=published");
            Assert.Contains("data-template-status=\"Published\"", publishedTemplates);
            Assert.Contains("Synthetic saved template", publishedTemplates);
            var card = Regex.Match(publishedTemplates,
                """<a href="([^"]+)" data-appraisal-create="template-detail" aria-haspopup="dialog">Synthetic saved template</a>""");
            Assert.True(card.Success);
            var cardUrl = WebUtility.HtmlDecode(card.Groups[1].Value);
            Assert.Contains("Synthetic saved template", WebUtility.HtmlDecode(await client.GetStringAsync(cardUrl)));
            var historicalTemplates = await client.GetStringAsync(templateRegister + "&TemplateStatus=historical");
            Assert.Contains("No matching templates", historicalTemplates);
            Assert.DoesNotContain("Synthetic saved template", historicalTemplates);
            var cycleCode="HTTP-CYCLE-"+Guid.NewGuid().ToString("N");
            var cycleSaved=await SetupPost(setupPath,new(){{"operation","save-cycle"},{"Input.Code",cycleCode},{"Input.Name","Synthetic saved cycle"},{"Input.TemplateVersionId",templateId.ToString()},{"Input.PeriodStart",Today.ToString("yyyy-MM-dd")},{"Input.PeriodEnd",Today.AddDays(30).ToString("yyyy-MM-dd")},{"Input.GoalsDue",Today.AddDays(2).ToString("yyyy-MM-dd")},{"Input.SelfDue",Today.AddDays(30).ToString("yyyy-MM-dd")},{"Input.ManagerDue",Today.AddDays(35).ToString("yyyy-MM-dd")},{"Input.FinalizationDue",Today.AddDays(40).ToString("yyyy-MM-dd")}});
            var cycle=await setupDb.Set<HrmsLogin.Models.AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.CycleCode==cycleCode);
            var roadmapPath = rootPath + "appraisal-cycles?Search=" + cycleCode;
            var roadmap = await client.GetStringAsync(roadmapPath);
            Assert.Contains("Synthetic saved cycle", roadmap);
            Assert.Contains($"data-cycle-drawer=\"cycle-roadmap-{cycle.Id}\"", roadmap);
            Assert.Contains("appraisal-roadmap-phase phase-3", roadmap);
            Assert.Contains("No participants yet", roadmap);
            Assert.Contains("No cycles match your filters", await client.GetStringAsync(roadmapPath + "&State=CLOSED"));
            var cycleDetails=await client.GetStringAsync(cycleSaved.Headers.Location);
            Assert.DoesNotContain("<h2>Participant progress</h2>",cycleDetails);Assert.Contains("Assign employee",cycleDetails);
            var assignPath = rootPath + $"staff-scorecard?Mode=assign&Id={cycle.Id}&ManageAssignmentsPopup=1";
            var emptyAssignment = await client.GetStringAsync(assignPath);
            Assert.Contains("data-assignment-management-dialog", emptyAssignment);
            Assert.Contains("Participant progress", emptyAssignment);
            Assert.Contains("No participants yet", emptyAssignment);
            await SetupPost(assignPath,new(){{"operation","assign-many"},{"Input.CycleId",cycle.Id.ToString()},{"Input.Version",Convert.ToBase64String(cycle.RowVersion)},{"Input.EmployeeIds",s.Employee.ToString()},{"Input.ReviewerId",s.Manager.ToString()}});
            var assignedPage=await client.GetStringAsync(assignPath);Assert.Contains("Participant progress",assignedPage);Assert.Contains("Fictional KPI employee",assignedPage);
            cycle=await setupDb.Set<HrmsLogin.Models.AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==cycle.Id);
            await SetupPost(rootPath+"appraisal-cycles",new(){{"operation","open-cycle"},{"Input.Id",cycle.Id.ToString()},{"Input.Version",Convert.ToBase64String(cycle.RowVersion)},{"Input.Reason","Synthetic open"}});
            Assert.Equal("OPEN",await setupDb.Set<HrmsLogin.Models.AppraisalCycle>().Where(c=>c.Id==cycle.Id).Select(c=>c.WorkflowState).SingleAsync());
            await using(var db=fixture.NewScopedContext(s.Company)){var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="my-appraisal");await db.RoleModulePermissions.Where(p=>p.ModuleId==module.Id&&p.CompanyId==s.Company&&p.RoleId==s.Role).ExecuteUpdateAsync(u=>u.SetProperty(p=>p.CanView,false));}
            using(var revoked=new HttpRequestMessage(HttpMethod.Get,detailUrl)){revoked.Headers.Add("X-Kpi-Actor","employee");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(revoked)).StatusCode);}
            if(hold>0)
            {
                await using(var db=fixture.NewScopedContext(s.Company)){var module=await db.Modules.SingleAsync(m=>m.RouteSlug=="my-appraisal");await db.RoleModulePermissions.Where(p=>p.ModuleId==module.Id&&p.CompanyId==s.Company&&p.RoleId==s.Role).ExecuteUpdateAsync(u=>u.SetProperty(p=>p.CanView,true));}
                Console.WriteLine("Fictional KPI browser check: "+host.Urls.Single()+rootPath+"appraisal-cycles");
                Console.WriteLine("Fictional employee review: "+host.Urls.Single()+detailUrl+"&testActor=employee");
                var stopFile=Environment.GetEnvironmentVariable("HRMS_KPI_BROWSER_DONE_FILE");
                var until=DateTimeOffset.UtcNow.AddSeconds(hold);
                while(DateTimeOffset.UtcNow<until&&(stopFile==null||!File.Exists(stopFile)))await Task.Delay(1000);
            }
        }
        finally{await host.StopAsync();}
    }
}
