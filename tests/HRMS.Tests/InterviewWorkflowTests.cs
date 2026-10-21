using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Xunit;

namespace HRMS.Tests;

// All writes use SqlServerFixture's uniquely named disposable DB. No delivery workers run.
public sealed partial class InterviewWorkflowTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static long seed=2500000;
    private readonly IDataProtectionProvider protection=new EphemeralDataProtectionProvider();
    private sealed record Scenario(long Company,long Hr,long First,long Second,long Position,long Vacancy,long Application,Dictionary<string,long> Ref);
    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        var id=Interlocked.Add(ref seed,100);var now=DateTimeOffset.UtcNow;
        db.Companies.Add(new(){Id=id,CompanyCode="IV"+id,CompanyName="Interview test",IsActive=true,Timezone="Asia/Kuala_Lumpur"});
        db.Departments.Add(new(){Id=id,CompanyId=id,DepartmentCode="TEST",DepartmentName="Test",IsActive=true});
        db.Positions.Add(new(){Id=id,CompanyId=id,DepartmentId=id,PositionCode="TEST",PositionTitle="Software engineer",IsActive=true});
        foreach(var actor in new[]{id,id+1,id+2})
        {
            db.Employees.Add(new(){Id=actor,CompanyId=id,FullName="Test member "+actor,EmployeeNo="I"+actor,IsActive=true});
            db.Users.Add(new(){Id=actor,EmployeeId=actor,Email="interview"+actor+"@invalid.test",PasswordHash="unused",IsActive=true,CreatedAt=now});
        }
        var references=new Dictionary<string,long>();
        foreach(var (type,codes) in new Dictionary<string,string[]>{["APPLICATION_STATUS"]=["READY_FOR_INTERVIEW","INTERVIEW","OFFER","REJECTED","ON_HOLD"],
            ["INTERVIEW_STATUS"]=["SCHEDULED","RESCHEDULED","COMPLETED","CANCELLED","NO_SHOW"],["INTERVIEW_RECOMMENDATION"]=["STRONG_HIRE","HIRE","HOLD","NO_HIRE","STRONG_NO_HIRE"],
            ["HIRING_DECISION"]=["NEXT_ROUND","OFFER","HOLD","REJECT"],["INTERVIEW_OUTCOME"]=["COMPLETED"],["VACANCY_STATUS"]=["OPEN"],["OFFER_STATUS"]=["DRAFT"]})
        {
            var referenceType=await db.ReferenceTypes.SingleOrDefaultAsync(t=>t.TypeCode==type);
            if(referenceType==null){referenceType=new(){TypeCode=type,Name=type,IsActive=true};db.Add(referenceType);await db.SaveChangesAsync();}
            foreach(var code in codes)
            {
                var value=await db.ReferenceValues.SingleOrDefaultAsync(r=>r.ReferenceTypeId==referenceType.Id&&r.ValueCode==code&&r.CompanyId==null);
                if(value==null){value=new(){ReferenceTypeId=referenceType.Id,ValueCode=code,ValueName=code,IsActive=true};db.Add(value);await db.SaveChangesAsync();}
                references[type+":"+code]=value.Id;
            }
        }
        var vacancy=new JobVacancy{CompanyId=id,PositionId=id,VacancyCode="VAC-IV"+id,Title="Engineering vacancy",IsActive=true,Openings=1,StatusId=references["VACANCY_STATUS:OPEN"],RecruiterUserId=id};db.Add(vacancy);await db.SaveChangesAsync();
        var application=new JobApplication{AppliedCompanyId=id,AppliedPositionId=id,VacancyId=vacancy.Id,ApplicationNo="APP-IV"+id,StatusId=references["APPLICATION_STATUS:READY_FOR_INTERVIEW"],ApplicationDate=now};db.Add(application);await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail{ApplicationId=application.Id,FullName="Fictional candidate",PersonalEmail="candidate"+id+"@invalid.test",MobileNo="0123456789"});await db.SaveChangesAsync();
        return new(id,id,id+1,id+2,id,vacancy.Id,application.Id,references);
    }
    private sealed class Navigation(bool coordinator,bool scheduler=true,bool includeMenu=false,bool stageOnly=false) : INavigationPermissionService
    {
        public bool IsDatabaseDriven=>true;public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user,CancellationToken ct=default)
        {
            var definition=new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER")!;
            if(includeMenu)definition=definition with{Groups=[new("Recruitment","briefcase",[new("Recruitment Management",RecruitmentModuleSlugs.Canonical,"View"),new("Recruitment Tools",RecruitmentModuleSlugs.Tools,"View")])]};
            return Task.FromResult<RoleDashboardDefinition?>(definition);
        }
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default)=>Task.FromResult<ModuleAccess?>(stageOnly && slug is RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools ? null : new(1,"TEST","Test",slug!,"Recruitment",scheduler,scheduler,false,coordinator,false,coordinator,coordinator||scheduler?"COMPANY":"ASSIGNED"));
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
    }
    private sealed class HostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName{get;set;}="Development";public string ApplicationName{get;set;}="HRMS.Tests";public string ContentRootPath{get;set;}=Path.GetTempPath();public string WebRootPath{get;set;}=Path.GetTempPath();
        public IFileProvider ContentRootFileProvider{get;set;}=new NullFileProvider();public IFileProvider WebRootFileProvider{get;set;}=new NullFileProvider();
    }
    private sealed class FixedHttpContext : IHttpContextAccessor { public HttpContext? HttpContext {get;set;} }
    private (RecruitmentService Service,InterviewsModel Page,RecruitmentArchiveService Archive) Services(HrmsDbContext db,Scenario s,long actor,bool coordinator=false,bool scheduler=false)
    {
        var http=new FixedHttpContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,actor.ToString()),new Claim(CompanyClaims.CompanyId,s.Company.ToString()),new Claim(ClaimTypes.Role,"HR_MANAGER")],"test"))}};
        var company=new CurrentCompanyContext(http);var audit=new HrmsAuditWriter(db,http);var clock=new CompanyTimeService(db,company);var nav=new Navigation(coordinator,scheduler);
        var lifecycle=new EmployeeLifecycleService(db,audit,http,company,new SystemParameterService(db,company));var security=new RecruitmentSecurity(db,nav,http,company,new CompanyContextService(db));
        var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Recruitment:PublicBaseUrl"]="https://hrms.invalid.test"}).Build());
        var personal=PersonalDataProtector.CreateForStandaloneVerifier(protection,new HostEnvironment());
        var service=new RecruitmentService(db,lifecycle,audit,personal,null!,security,new RecruitmentMessaging(db,protection,settings,templates:EmailTemplateTestSetup.Renderer(db)),settings,clock);
        var page=new InterviewsModel(db,service,security,nav,clock,protection,personal){PageContext=new PageContext{HttpContext=http.HttpContext}};
        return(service,page,new(db,security,service,lifecycle,audit));
    }
    private static string Version(byte[] value)=>Convert.ToBase64String(value);
    private static RecruitmentInput Schedule(Scenario s,int round=1)=>new(){ApplicationId=s.Application,RoundNo=round,Status="SCHEDULED",ScheduledStart=DateTimeOffset.UtcNow.AddHours(-2),ScheduledEnd=DateTimeOffset.UtcNow.AddHours(-1),InterviewMode="VIRTUAL",MeetingUrl="https://meeting.invalid.test/interview",InterviewerIds=[s.First,s.Second],LeadInterviewerId=s.First};
    private async Task<long> Create(HrmsDbContext db,Scenario s)=>await Services(db,s,s.Hr,true,true).Service.SaveAsync("interviews",Schedule(s),default);
    private static async Task<ApplicationInterview> Round(HrmsDbContext db,long id)=>await db.Set<ApplicationInterview>().AsNoTracking().SingleAsync(i=>i.Id==id);
    private async Task Submit(HrmsDbContext db,Scenario s,long interview,long actor,bool final=true)
    {
        var round=await Round(db,interview);var feedback=await db.Set<InterviewFeedback>().AsNoTracking().SingleOrDefaultAsync(f=>f.InterviewId==interview&&f.InterviewerEmployeeId==actor&&f.DeletedAt==null);
        await Services(db,s,actor).Service.SaveInterviewScorecardAsync(new(){InterviewId=interview,InterviewVersion=Version(round.RowVersion),RowVersion=feedback==null?null:Version(feedback.RowVersion),Submit=final,
            RecommendationId=final?s.Ref["INTERVIEW_RECOMMENDATION:HIRE"]:null,Ratings=InterviewScorecards.Read<InterviewCriterion>(round.CriteriaJson).Select(c=>new InterviewRating{Key=c.Key,Score=final?4:null,Evidence=final?"SECRET independent evidence":"SECRET private draft"}).ToList()},default);
    }
    private async Task Complete(HrmsDbContext db,Scenario s,long id)
    {
        var round=await Round(db,id);var input=Schedule(s,round.RoundNo);input.Id=id;input.RowVersion=Version(round.RowVersion);input.ScheduledStart=round.ScheduledStart;input.ScheduledEnd=round.ScheduledEnd;input.Status="COMPLETED";input.OutcomeId=s.Ref["INTERVIEW_OUTCOME:COMPLETED"];input.ScorecardTemplateId=round.ScorecardTemplateId;
        await Services(db,s,s.Hr,true,true).Service.SaveAsync("interviews",input,default);
    }
    private async Task Release(HrmsDbContext db,Scenario s,long id)=>await Services(db,s,s.Hr,true,true).Service.ManageInterviewEvaluationAsync(id,Version((await Round(db,id)).RowVersion),"release",null,null,default);
    private async Task Decide(HrmsDbContext db,Scenario s,string action)
    {
        var app=await db.Set<JobApplication>().AsNoTracking().SingleAsync(a=>a.Id==s.Application);
        await Services(db,s,s.Hr,true,true).Service.DecisionAsync(new(){ApplicationId=app.Id,RowVersion=Version(app.RowVersion),Action=action,Notes="Recorded human decision reason",SendRejectionEmail=true},default);
    }
    [Fact]
    public async Task Draft_submit_release_hold_resume_next_round_preserves_independence_and_history()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);
        await Submit(db,s,id,s.First,false);
        Assert.False(await Services(db,s,s.Hr,true,true).Service.AllInterviewEvaluationsResolvedAsync(id,default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Release(db,s,id));
        var firstPage=Services(db,s,s.First).Page;firstPage.Id=id;Assert.IsType<PageResult>(await firstPage.OnGetAsync(default));Assert.NotNull(firstPage.OwnFeedback);Assert.Empty(firstPage.Reviews);
        await Submit(db,s,id,s.First);await Assert.ThrowsAsync<EmployeeRuleException>(()=>Submit(db,s,id,s.First));
        var peer=Services(db,s,s.Second,true,true).Page;peer.Id=id;Assert.IsType<PageResult>(await peer.OnGetAsync(default));Assert.Empty(peer.Reviews);Assert.Null(peer.OwnFeedback);Assert.False(peer.CanCoordinate);
        Assert.Empty(await Services(db,s,s.Second,true,true).Service.VisibleInterviewFeedbackAsync(await Round(db,id),default));
        await Submit(db,s,id,s.Second);await Complete(db,s,id);
        Assert.Empty(await Services(db,s,s.First).Service.VisibleInterviewFeedbackAsync(await Round(db,id),default));
        Assert.Equal(2,(await Services(db,s,s.Hr,true,true).Service.VisibleInterviewFeedbackAsync(await Round(db,id),default)).Count);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Decide(db,s,"OFFER"));await Release(db,s,id);
        Assert.Equal(2,(await Services(db,s,s.First).Service.VisibleInterviewFeedbackAsync(await Round(db,id),default)).Count);
        await Decide(db,s,"HOLD");Assert.NotNull((await Round(db,id)).OnHoldAt);await Assert.ThrowsAsync<EmployeeRuleException>(()=>Decide(db,s,"OFFER"));
        await Decide(db,s,"RESUME");Assert.Null((await Round(db,id)).OnHoldAt);await Decide(db,s,"NEXT_ROUND");
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Decide(db,s,"NEXT_ROUND"));
        var next=await Services(db,s,s.Hr,true,true).Service.SaveAsync("interviews",Schedule(s,2),default);
        Assert.Equal(2,(await Round(db,next)).RoundNo);Assert.Equal(2,await db.Set<InterviewFeedback>().CountAsync(f=>f.InterviewId==id&&f.SubmittedAt!=null));
        Assert.True(await db.Set<InterviewEvent>().AnyAsync(e=>e.InterviewId==id&&e.Action=="RESUMED"));
    }
    [Fact]
    public async Task Corrections_preserve_original_and_revoke_release_until_resubmitted()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);await Submit(db,s,id,s.First);await Submit(db,s,id,s.Second);await Release(db,s,id);
        var original=await db.Set<InterviewFeedback>().AsNoTracking().SingleAsync(f=>f.InterviewId==id&&f.InterviewerEmployeeId==s.First);
        await Services(db,s,s.Hr,true,true).Service.ManageInterviewEvaluationAsync(id,Version((await Round(db,id)).RowVersion),"reopen",s.First,"Correct evidence transcription",default);
        Assert.Null((await Round(db,id)).EvaluationsReleasedAt);Assert.False(await Services(db,s,s.Hr,true,true).Service.AllInterviewEvaluationsResolvedAsync(id,default));
        var revision=await db.Set<InterviewFeedbackRevision>().SingleAsync(r=>r.FeedbackId==original.Id);
        var personal=PersonalDataProtector.CreateForStandaloneVerifier(protection,new HostEnvironment());
        var stored=JsonSerializer.Deserialize<InterviewFeedback>(personal.DecryptForAuthorizedView(revision.SubmissionCiphertext))!;Assert.Equal(original.SubmittedAt,stored.SubmittedAt);Assert.Equal(original.ScoresJson,stored.ScoresJson);
        await Submit(db,s,id,s.First);await Release(db,s,id);Assert.Equal(1,await db.Set<InterviewFeedbackRevision>().CountAsync(r=>r.FeedbackId==original.Id));
    }
    [Fact]
    public async Task Removed_panel_and_cross_company_cannot_get_or_post_scorecards()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);
        var assignment=await db.Set<ApplicationInterviewer>().SingleAsync(p=>p.InterviewId==id&&p.InterviewerEmployeeId==s.First);assignment.DeletedAt=DateTimeOffset.UtcNow;await db.SaveChangesAsync();
        var page=Services(db,s,s.First).Page;page.Id=id;Assert.IsType<ForbidResult>(await page.OnGetAsync(default));await Assert.ThrowsAsync<EmployeeRuleException>(()=>Submit(db,s,id,s.First));
        var other=await Seed(db);var otherPage=Services(db,other,other.Hr,true,true).Page;otherPage.Id=id;Assert.IsType<ForbidResult>(await otherPage.OnGetAsync(default));
        var version=Version((await Round(db,id)).RowVersion);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Services(db,other,other.Hr,true,true).Service.ManageInterviewEvaluationAsync(id,version,"release",null,null,default));
    }
    [Fact]
    public async Task Waived_evaluation_is_excluded_but_draft_never_satisfies_required_feedback()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);await Submit(db,s,id,s.First);await Submit(db,s,id,s.Second,false);await Complete(db,s,id);
        var archive=Services(db,s,s.Hr,true,true).Archive;Assert.False((await archive.EligibilityBatchAsync("interviews",[id],default))[id].Allowed);
        await Services(db,s,s.Hr,true,true).Service.ManageInterviewEvaluationAsync(id,Version((await Round(db,id)).RowVersion),"waive",s.Second,"Interviewer unavailable after interview",default);
        Assert.True(await Services(db,s,s.Hr,true,true).Service.AllInterviewEvaluationsResolvedAsync(id,default));await Release(db,s,id);await Decide(db,s,"REJECT");
        Assert.True((await archive.EligibilityBatchAsync("interviews",[id],default))[id].Allowed);
        var mail=await db.Set<RecruitmentEmail>().SingleAsync(m=>m.ApplicationId==s.Application&&m.TemplateCode=="REJECTION");
        var body=JsonSerializer.Deserialize<RecruitmentMail>(protection.CreateProtector("Recruitment.Email.v1").Unprotect(mail.Payload))!.Body;
        Assert.DoesNotContain("SECRET",body);Assert.DoesNotContain("Recorded human",body);
    }
    [Fact]
    public async Task Scheduling_snapshots_templates_replaces_cancelled_same_round_and_audits_round_skip()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var hr=Services(db,s,s.Hr,true,true).Service;
        var template=new InterviewTemplateInput{Name="Engineer "+s.Company,PositionId=s.Position};var templateId=await hr.SaveInterviewTemplateAsync(template,default);
        var schedule=Schedule(s);schedule.ScorecardTemplateId=templateId;var id=await hr.SaveAsync("interviews",schedule,default);var snapshot=(await Round(db,id)).CriteriaJson;
        var stored=await db.Set<InterviewScorecardTemplate>().AsNoTracking().SingleAsync(t=>t.Id==templateId);template.Id=templateId;template.RowVersion=Version(stored.RowVersion);template.Criteria[0].Weight=9;await hr.SaveInterviewTemplateAsync(template,default);
        Assert.Equal(snapshot,(await Round(db,id)).CriteriaJson);await Assert.ThrowsAsync<EmployeeRuleException>(()=>hr.SaveAsync("interviews",schedule,default));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>hr.SaveAsync("interviews",Schedule(s,2),default));
        var stale=await Round(db,id);schedule.Id=id;schedule.RowVersion=Version(stale.RowVersion);schedule.ScheduledStart=stale.ScheduledStart;schedule.ScheduledEnd=stale.ScheduledEnd;schedule.Status="CANCELLED";schedule.Reason="Candidate cancelled appointment";await hr.SaveAsync("interviews",schedule,default);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>hr.SaveAsync("interviews",schedule,default));
        // Rule 2: Cancelled Round 1 keeps next valid round as Round 1; jumping to Round 2 without AllowRoundSkip is rejected.
        Assert.Equal(1, await hr.GetNextValidRoundAsync(s.Application, default));
        await Assert.ThrowsAsync<EmployeeRuleException>(() => hr.SaveAsync("interviews", Schedule(s, 2), default));
        var replacement = Schedule(s, 1);
        var replacementId = await hr.SaveAsync("interviews", replacement, default);
        Assert.True(replacementId > id);
        Assert.Equal(1, (await Round(db, replacementId)).RoundNo);
        // Cancel the replacement and verify an authorized coordinator can record an audited round-skip exception.
        var repRound = await Round(db, replacementId);
        replacement.Id = replacementId; replacement.RowVersion = Version(repRound.RowVersion); replacement.ScheduledStart = repRound.ScheduledStart; replacement.ScheduledEnd = repRound.ScheduledEnd; replacement.Status = "CANCELLED"; replacement.Reason = "Panel unavailable";
        await hr.SaveAsync("interviews", replacement, default);
        var skipped = Schedule(s, 2); skipped.AllowRoundSkip = true; skipped.Reason = "Authorized executive fast-track skip to Round 2";
        await Assert.ThrowsAsync<EmployeeRuleException>(() => Services(db, s, s.Hr, false, true).Service.SaveAsync("interviews", skipped, default));
        var skippedId = await hr.SaveAsync("interviews", skipped, default);
        Assert.Equal(2, (await Round(db, skippedId)).RoundNo);
        Assert.True(await db.Set<InterviewEvent>().AnyAsync(e => e.InterviewId == skippedId && e.Action == "ROUND_SKIPPED"));
    }
    [Fact]
    public async Task No_show_allows_new_round_or_rejection_but_never_offer_without_evaluation()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);var round=await Round(db,id);
        var input=Schedule(s);input.Id=id;input.RowVersion=Version(round.RowVersion);input.ScheduledStart=round.ScheduledStart;input.ScheduledEnd=round.ScheduledEnd;input.Status="NO_SHOW";input.Reason="Candidate did not attend appointment";
        await Services(db,s,s.Hr,true,true).Service.SaveAsync("interviews",input,default);await Assert.ThrowsAsync<EmployeeRuleException>(()=>Decide(db,s,"OFFER"));await Decide(db,s,"NEXT_ROUND");Assert.Empty(await db.Set<InterviewFeedback>().Where(f=>f.InterviewId==id).ToListAsync());
    }
    [Fact]
    public async Task Legacy_feedback_preserves_original_score_and_timestamp()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);var round=await db.Set<ApplicationInterview>().SingleAsync(i=>i.Id==id);round.CriteriaJson=null;
        var time=DateTimeOffset.UtcNow.AddHours(-1);db.Add(new InterviewFeedback{InterviewId=id,InterviewerEmployeeId=s.First,OverallScore=3,RecommendationId=s.Ref["INTERVIEW_RECOMMENDATION:HIRE"],SubmittedAt=time});await db.SaveChangesAsync();
        var page=Services(db,s,s.First).Page;page.Id=id;Assert.IsType<PageResult>(await page.OnGetAsync(default));Assert.True(page.LegacyRound);Assert.Equal(3,page.OwnFeedback!.OverallScore);Assert.Equal(time,page.OwnFeedback.SubmittedAt);Assert.Null(page.OwnFeedback.WeightedScore);Assert.Null(page.OwnFeedback.ScoresJson);
    }
    [Theory]
    [InlineData("CANCELLED")]
    [InlineData("NO_SHOW")]
    public async Task Held_exception_round_cannot_be_archived_or_bypassed_by_scheduling(string status)
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);var round=await Round(db,id);
        var input=Schedule(s);input.Id=id;input.RowVersion=Version(round.RowVersion);input.ScheduledStart=round.ScheduledStart;input.ScheduledEnd=round.ScheduledEnd;input.Status=status;input.Reason="Fictional candidate could not attend";
        var hr=Services(db,s,s.Hr,true,true);await hr.Service.SaveAsync("interviews",input,default);await Decide(db,s,"HOLD");
        Assert.False((await hr.Archive.EligibilityBatchAsync("interviews",[id],default))[id].Allowed);
        var expectedNextRound = status == "CANCELLED" ? 1 : 2;
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>hr.Service.SaveAsync("interviews",Schedule(s,expectedNextRound),default));
        await Decide(db,s,"RESUME");
        Assert.True((await hr.Archive.EligibilityBatchAsync("interviews",[id],default))[id].Allowed);
        Assert.True(await hr.Service.SaveAsync("interviews",Schedule(s,expectedNextRound),default)>id);
    }
    [Fact]
    public async Task Approved_offer_handoff_changes_stage_without_creating_offer_or_employee()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);await Submit(db,s,id,s.First);await Submit(db,s,id,s.Second);await Complete(db,s,id);await Release(db,s,id);await Decide(db,s,"OFFER");
        var app=await db.Set<JobApplication>().AsNoTracking().SingleAsync(a=>a.Id==s.Application);Assert.Equal(s.Ref["APPLICATION_STATUS:OFFER"],app.StatusId);Assert.Null(app.ConvertedEmployeeId);Assert.False(await db.Set<JobOffer>().AnyAsync(o=>o.ApplicationId==s.Application));
    }

    [Fact]
    public async Task Concurrent_scheduling_has_one_winner_and_stale_draft_cannot_overwrite()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);
        async Task<bool> Attempt()
        {
            await using var attempt=fixture.NewContext();
            try{await Create(attempt,s);return true;}catch(Exception error)when(error is EmployeeRuleException or DbUpdateException){return false;}
        }
        var result=await Task.WhenAll(Attempt(),Attempt());Assert.Single(result,w=>w);
        var round=await db.Set<ApplicationInterview>().AsNoTracking().SingleAsync(i=>i.ApplicationId==s.Application);await Submit(db,s,round.Id,s.First,false);
        var original=await db.Set<InterviewFeedback>().AsNoTracking().SingleAsync(f=>f.InterviewId==round.Id);
        await Submit(db,s,round.Id,s.First,false);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Services(db,s,s.First).Service.SaveInterviewScorecardAsync(new(){InterviewId=round.Id,InterviewVersion=Version(round.RowVersion),RowVersion=Version(original.RowVersion),Ratings=InterviewScorecards.Read<InterviewCriterion>(round.CriteriaJson).Select(c=>new InterviewRating{Key=c.Key}).ToList()},default));
    }

    [Fact]
    public async Task Panel_conflicts_require_coordinator_and_audited_override_reason()
    {
        await using var db=fixture.NewContext();var s=await Seed(db);var id=await Create(db,s);var first=await Round(db,id);
        var app=new JobApplication{AppliedCompanyId=s.Company,AppliedPositionId=s.Position,VacancyId=s.Vacancy,ApplicationNo="CLASH-"+s.Company,ApplicationDate=DateTimeOffset.UtcNow,StatusId=s.Ref["APPLICATION_STATUS:READY_FOR_INTERVIEW"]};db.Add(app);await db.SaveChangesAsync();
        db.Add(new ApplicantPersonalDetail{ApplicationId=app.Id,FullName="Fictional overlapping candidate",PersonalEmail="clash@invalid.test"});await db.SaveChangesAsync();
        var input=Schedule(s with{Application=app.Id});input.ScheduledStart=first.ScheduledStart;input.ScheduledEnd=first.ScheduledEnd;
        var hr=Services(db,s,s.Hr,true,true).Service;
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>hr.SaveAsync("interviews",input,default));
        input.AcknowledgeInterviewClash=true;await Assert.ThrowsAsync<EmployeeRuleException>(()=>hr.SaveAsync("interviews",input,default));
        input.OverrideReason="Panel confirms both appointments can be accommodated";
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>Services(db,s,s.Hr,false,true).Service.SaveAsync("interviews",input,default));
        Assert.True(await hr.SaveAsync("interviews",input,default)>0);
    }
}
