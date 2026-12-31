using System.Net;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    private async Task<WebApplication> FeedbackHost(KpiScenario s, int port = 0)
    {
        var root=ModuleAuditNavigationMigrationTests.Root();
        var b=WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName=typeof(FeedbackModel).Assembly.GetName().Name,ContentRootPath=root,WebRootPath=Path.Combine(root,"wwwroot"),EnvironmentName="Development" });
        b.Configuration["KpiAppraisal:Enabled"]="true";b.WebHost.UseUrls("http://127.0.0.1:"+port);b.Logging.ClearProviders();
        b.Services.AddSingleton(new KpiWebIdentity(s));b.Services.AddAuthentication("KpiTest").AddScheme<AuthenticationSchemeOptions,KpiAuthentication>("KpiTest",_=>{});b.Services.AddAuthorization();b.Services.AddHttpContextAccessor();b.Services.AddSignalR();
        b.Services.AddTestLocalization();
        b.Services.AddRazorPages().AddApplicationPart(typeof(FeedbackModel).Assembly);
        b.Services.AddScoped(sp=>fixture.NewScopedContext(s.Company,sp.GetRequiredService<IHttpContextAccessor>()));
        b.Services.AddSingleton<IRoleDashboardCatalog,RoleDashboardCatalog>();b.Services.AddSingleton<IRoleDashboardResolver,RoleDashboardResolver>();b.Services.AddSingleton<ISystemThemeService,KpiTheme>();
        b.Services.AddScoped<ICurrentCompanyContext,CurrentCompanyContext>();b.Services.AddScoped<ICompanyTimeService,CompanyTimeService>();b.Services.AddScoped<ICompanyContextService,CompanyContextService>();b.Services.AddScoped<ISystemParameterService,SystemParameterService>();
        b.Services.AddScoped<INavigationPermissionService>(sp=>Navigation(sp.GetRequiredService<HrmsDbContext>(),sp.GetRequiredService<IHttpContextAccessor>()));b.Services.AddScoped<IHrmsAuditWriter,HrmsAuditWriter>();b.Services.AddScoped<AppraisalAuthorization>();b.Services.AddScoped<AppraisalService>();b.Services.AddScoped<FeedbackService>();b.Services.AddScoped<NotificationAccess>();b.Services.AddScoped<NotificationInbox>();
        b.Services.AddScoped<IAssignedWorkService, AssignedWorkService>();
        var host=b.Build();host.UseStaticFiles();host.UseRouting();host.UseAuthentication();host.UseAuthorization();host.MapRazorPages();host.MapHub<NotificationHub>("/notifications/hub");
        await host.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));return host;
    }
    [Fact]
    public async Task Feedback_HTTP_full_pages_CSRF_draft_binding_submit_locking_role_checks_and_navigation()
    {
        var(s,cycle,appraisal,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var hr=Feedback(db,s.HrUser,s.Company);
        var round=await FeedbackRoundDraft(hr,s,cycle,reviewers);
        var hold=int.TryParse(Environment.GetEnvironmentVariable("HRMS_FEEDBACK_BROWSER_HOLD_SECONDS"),out var seconds)?Math.Clamp(seconds,0,1200):0;
        await using var host=await FeedbackHost(s,hold>0?5199:0);
        using var client=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false }) { BaseAddress=new Uri(host.Urls.Single()) };
        const string path="/Dashboard/kpi-tester/feedback/";
        async Task<string> Get(string url,string actor="hr")
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.Add("X-Kpi-Actor",actor);
            var response=await client.SendAsync(request);var html=await response.Content.ReadAsStringAsync();Assert.True(response.StatusCode==HttpStatusCode.OK,$"{url} {response.StatusCode}: {html}");Assert.True(response.Headers.CacheControl?.NoStore);return html;
        }
        async Task<HttpResponseMessage> Post(string url,string actor,Dictionary<string,string> data)
        {
            var html=await Get(url,actor);
            data["__RequestVerificationToken"]=WebUtility.HtmlDecode(Regex.Match(html,"name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value);
            using var request=new HttpRequestMessage(HttpMethod.Post,url);request.Headers.Add("X-Kpi-Actor",actor);request.Content=new FormUrlEncodedContent(data);return await client.SendAsync(request);
        }
        var bridge = WebUtility.HtmlDecode(await Get($"/Dashboard/kpi-tester/appraisal/appraisal-cycles?FocusCycleId={cycle}"));
        Assert.Contains("360° feedback", bridge);
        Assert.Contains("/feedback/appraisal-360", bridge);
        var roundDetails = WebUtility.HtmlDecode(await Get(path+$"appraisal-360?Id={round}"));
        Assert.Contains($"/appraisal/appraisal-cycles?FocusCycleId={cycle}", roundDetails);
        var preview = await Get($"/Dashboard/kpi-tester/appraisal/appraisal-cycles?handler=CyclePreview&FocusCycleId={cycle}");
        Assert.Contains($"id=\"feedback-cycle-{cycle}\"", preview);
        Assert.DoesNotContain("dashboard-page-content", preview);
        var filteredBridge = await Get($"/Dashboard/kpi-tester/appraisal/appraisal-cycles?Search=no-matching-cycle&FocusCycleId={cycle}");
        Assert.Contains($"id=\"cycle-roadmap-{cycle}\"", filteredBridge);
        var prefilled=await Get(path+$"appraisal-360?CycleFilter={cycle}&Create=true");
        Assert.Contains("Appraisal participant",prefilled);Assert.Contains("A formal appraisal is optional",prefilled);
        Assert.Contains("data-feedback-auto=\"true\"",prefilled);
        foreach(var slug in new[]{"360-appraisal","appraisal-360","assigned-peer-reviews","assigned-360-reviews"})
        {
            var response=await client.GetAsync("/Dashboard/kpi-tester/module/"+slug);
            Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
            Assert.Contains("/feedback/",response.Headers.Location!.ToString());
            Assert.DoesNotContain("not available",await response.Content.ReadAsStringAsync(),StringComparison.OrdinalIgnoreCase);
        }
        var register=await Get(path+"appraisal-360");Assert.Contains("data-feedback-wizard",register);Assert.Contains("Feedback rounds",register);
        Assert.Contains("/Dashboard/kpi-tester/assigned-work", register);
        Assert.DoesNotContain("/module/team-appraisals", register);
        Assert.Contains("Assigned to Me", register);
        Assert.DoesNotContain("/module/assigned-peer-reviews", register);
        Assert.DoesNotContain("/module/assigned-360-reviews", register);
        foreach(var tab in new[]{"assignments","summary","settings"}) Assert.Contains("feedback.css",await Get(path+$"appraisal-360?Id={round}&Tab={tab}"));
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync(path+$"appraisal-360?Id={round}",new FormUrlEncodedContent(new Dictionary<string,string>{{"operation","open"}}))).StatusCode);
        var opened=await Post(path+$"appraisal-360?Id={round}","hr",new(){{"operation","open"},{"Input.Version",await FeedbackVersion(db,round)}});Assert.Equal(HttpStatusCode.Redirect,opened.StatusCode);
        var task=(await hr.Assignments(round,default)).Single(t=>t.Assignment.ReviewerId==s.Manager);
        var url=path+$"assigned-peer-reviews?Review={task.Assignment.Id}";
        var inbox=await Get(path+"assigned-peer-reviews","manager");Assert.Contains("Fictional KPI Employee",inbox);Assert.Contains("aria-label=\"1 pending\"",inbox);
        var form=await Get(url,"manager");Assert.Contains("data-feedback-review",form);Assert.Contains("Consistently",form);Assert.DoesNotContain("<dialog class=\"feedback-dialog feedback-create",form);
        var draft=await Post(url,"manager",new(){{"operation","save"},{"Input.Version",Convert.ToBase64String(task.Assignment.RowVersion)},{"Input.Answers[0].Rating","4"},{"Input.Answers[0].Comment","PRIVATE synthetic draft"},{"Input.Answers[1].Comment",""}});
        Assert.True(draft.StatusCode==HttpStatusCode.Redirect,await draft.Content.ReadAsStringAsync());
        var saved=await Feedback(db,s.ManagerUser,s.Company).Task(task.Assignment.Id,default);Assert.NotNull(saved.Assignment.SavedAt);Assert.Null(saved.Assignment.SubmittedAt);
        Assert.Contains("PRIVATE synthetic draft",await Get(url,"manager"));
        var sent=await Post(url,"manager",new(){{"operation","submit"},{"Input.Version",Convert.ToBase64String(saved.Assignment.RowVersion)},{"Input.Answers[0].Rating","4"},{"Input.Answers[0].Comment","PRIVATE synthetic draft"},{"Input.Answers[1].Rating","5"},{"Input.Answers[1].Comment",""}});
        Assert.True(sent.StatusCode==HttpStatusCode.Redirect,await sent.Content.ReadAsStringAsync());
        Assert.DoesNotContain("Submit review",await Get(url,"manager"));Assert.Contains("Read response",await Get(path+$"appraisal-360?Id={round}"));
        using(var wrong=new HttpRequestMessage(HttpMethod.Get,url)){wrong.Headers.Add("X-Kpi-Actor","employee");Assert.Equal(HttpStatusCode.Forbidden,(await client.SendAsync(wrong)).StatusCode);}
        using(var anon=new HttpRequestMessage(HttpMethod.Get,path+"appraisal-360")){anon.Headers.Add("X-Kpi-Actor","anonymous");Assert.Equal(HttpStatusCode.Unauthorized,(await client.SendAsync(anon)).StatusCode);}
        var hrModule=await db.Modules.SingleAsync(m=>m.RouteSlug=="appraisal-360");var permission=db.RoleModulePermissions.Where(p=>p.ModuleId==hrModule.Id&&p.CompanyId==s.Company&&p.RoleId==s.Role);
        await permission.ExecuteUpdateAsync(p=>p.SetProperty(p=>p.CanCreate,false).SetProperty(p=>p.CanEdit,false).SetProperty(p=>p.CanApprove,false));
        var view=await Get(path+"appraisal-360");Assert.DoesNotContain("data-feedback-wizard",view);
        var denied=await Post(path+$"appraisal-360?Id={round}","hr",new(){{"operation","deadline"},{"Input.Version",await FeedbackVersion(db,round)},{"Input.Due",Today.AddDays(20).ToString("yyyy-MM-dd")},{"Input.Reason","Forbidden test"}});Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
        await permission.ExecuteUpdateAsync(p=>p.SetProperty(p=>p.CanViewSensitive,false));
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync(path+"appraisal-360")).StatusCode);
        Assert.True(await db.AuditLogs.AnyAsync(a=>a.EntityType=="FeedbackAccessDenied"&&a.UserId==s.HrUser));
        // Restore synthetic permissions for optional browser inspection only.
        await permission.ExecuteUpdateAsync(p=>p.SetProperty(p=>p.CanCreate,true).SetProperty(p=>p.CanEdit,true).SetProperty(p=>p.CanApprove,true).SetProperty(p=>p.CanViewSensitive,true));
        // Render the actual released-summary projection through My Appraisal.
        foreach(var reviewer in reviewers.Where(r=>r.Employee!=s.Manager))
        {
            var reviewerService=Feedback(db,reviewer.User,s.Company);var responseTask=Assert.Single(await reviewerService.Inbox("assigned-360-reviews",default));
            await reviewerService.Save(responseTask.Assignment.Id,Convert.ToBase64String(responseTask.Assignment.RowVersion),[new(4,"Raw private response"),new(5,null)],true,default);
        }
        await hr.Manage(round,await FeedbackVersion(db,round),"release","",s.Employee,0,"",Today,"Works thoughtfully with colleagues","Share progress earlier",default);
        await db.Set<Appraisal>().Where(a=>a.Id==appraisal).ExecuteUpdateAsync(p=>p.SetProperty(a=>a.ReleasedAt,DateTimeOffset.UtcNow));
        var released=await Get($"/Dashboard/kpi-tester/appraisal/my-appraisal?Mode=view&Id={appraisal}","employee");
        Assert.Contains("Works thoughtfully with colleagues",released);Assert.DoesNotContain("Raw private response",released);Assert.DoesNotContain("PRIVATE synthetic draft",released);
        var overview=await Get("/Dashboard/kpi-tester/appraisal/my-appraisal","employee");
        Assert.Contains("Official appraisals",overview);Assert.Contains("Released feedback",overview);
        Assert.Contains("data-score-results", overview);
        Assert.Contains("popovertarget=\"my-appraisal-guidance\"", overview);
        Assert.DoesNotContain("COLLEAGUES’ PERSPECTIVES",overview);
        Assert.Contains("Works thoughtfully with colleagues",overview);Assert.DoesNotContain("Raw private response",overview);
        Assert.DoesNotContain("Page 1 of 1",overview);
        var inspectionRound=await FeedbackRoundDraft(hr,s,cycle,reviewers);
        await hr.Manage(inspectionRound,await FeedbackVersion(db,inspectionRound),"open","",0,0,"",Today,"","",default);
        var inspectionTask=(await hr.Assignments(inspectionRound,default)).Single(t=>t.Assignment.ReviewerId==s.Manager);
        if(hold>0) { Console.WriteLine($"FEEDBACK BROWSER FIXTURE {host.Urls.Single()} round={inspectionRound} review={inspectionTask.Assignment.Id} released={round} appraisal={appraisal}");await Task.Delay(TimeSpan.FromSeconds(hold)); }
    }
    [Fact]
    public async Task Feedback_notifications_target_reviewers_resolve_on_submit_and_recheck_grants()
    {
        var(s,cycle,_,reviewers)=await FeedbackSeed();await using var db=fixture.NewScopedContext(s.Company);var hr=Feedback(db,s.HrUser,s.Company);
        var round=await FeedbackRoundDraft(hr,s,cycle,reviewers);await hr.Manage(round,await FeedbackVersion(db,round),"open","",0,0,"",Today,"","",default);
        var http=Http(s.HrUser,s.Company);var nav=Navigation(db,http);var access=new NotificationAccess(db,nav,new CompanyContextService(db));var router=new NotificationRouter(db,access);
        var events=await db.NotificationEvents.Where(e=>e.EntityType==nameof(FeedbackAssignment)&&db.Set<FeedbackAssignment>().Where(a=>a.RoundId==round).Select(a=>a.Id).Contains(e.EntityId)).ToListAsync();
        foreach(var e in events)await router.RouteAsync(e,default);await db.SaveChangesAsync();
        var recipients=await db.NotificationRecipients.Where(r=>r.EntityType==nameof(FeedbackAssignment)&&events.Select(e=>e.Id).Contains(r.EventId)).ToListAsync();Assert.Equal(3,recipients.Count);Assert.DoesNotContain(recipients,r=>r.UserId==s.EmployeeUser||r.UserId==s.HrUser);
        var recipient=recipients.Single(r=>r.UserId==s.ManagerUser);Assert.True(await access.IsOpenAsync(recipient,default));Assert.Contains("/feedback/assigned-360-reviews?Review=",NotificationAccess.RecordUrl(recipient,"kpi-tester"));
        var task=await Feedback(db,s.ManagerUser,s.Company).Task(recipient.EntityId,default);await Feedback(db,s.ManagerUser,s.Company).Save(task.Assignment.Id,Convert.ToBase64String(task.Assignment.RowVersion),[new(5,null),new(5,null)],true,default);
        access.Reset();Assert.False(await access.IsOpenAsync(recipient,default));Assert.True(await access.CanViewAsync(recipient,default));
        recipient.CompanyId=s.OtherCompany;access.Reset();Assert.False(await access.CanViewAsync(recipient,default));
    }
}
