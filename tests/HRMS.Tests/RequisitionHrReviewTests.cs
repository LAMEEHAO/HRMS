using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed partial class InterviewWorkflowTests
{
    // This class's fixture is sequential. Activation is always removed, so the original
    // legacy regression tests run their unchanged workflow even after these tests.
    private async Task WithHrReview(Func<HrmsDbContext,Scenario,Task> test)
    {
        await using var db = fixture.NewContext(notifications:true);
        var s = await SeedCombinedRequisition(db);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while(root != null && !File.Exists(Path.Combine(root.FullName,"Database","099_RequisitionHrReview.sql"))) root = root.Parent;
        Assert.NotNull(root);
        var approvedScript = "EXEC sys.sp_set_session_context @key=N'HRMS_HrReviewApproved',@value=1;\n" + await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","099_RequisitionHrReview.sql"));
        await db.Database.ExecuteSqlRawAsync(approvedScript);
        try
        {
            db.Add(new RequisitionHrRule { CompanyId=s.Company,ReviewerUserId=s.Hr,CreatedAt=DateTimeOffset.UtcNow,CreatedBy=s.Second });
            await db.SaveChangesAsync(); await test(db,s);
        }
        finally
        {
            db.ChangeTracker.Clear();
            await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_dropextendedproperty @name=N'HRMS_WorkflowVersion',@level0type=N'SCHEMA',@level0name=N'dbo',@level1type=N'TABLE',@level1name=N'requisition_hr_routes'");
        }
    }
    private sealed class HrNavigation(long admin) : INavigationPermissionService
    {
        private readonly Navigation basis = new(true,true);
        public bool IsDatabaseDriven=>true; public IReadOnlyList<string> SystemRoleCodes=>[];
        public bool IsSystemRoleCode(string? code)=>false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user,CancellationToken ct=default)=>basis.GetDefinitionAsync(user,ct);
        public Task<IReadOnlyDictionary<long,ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user,CancellationToken ct=default)=>Task.FromResult<IReadOnlyDictionary<long,ModuleAccess>?>(null);
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user,string? slug,CancellationToken ct=default) =>
            slug == RecruitmentService.HrReviewConfigurationModule && user.FindFirstValue(ClaimTypes.NameIdentifier)!=admin.ToString()
                ? Task.FromResult<ModuleAccess?>(null) : basis.GetModuleAccessAsync(user,slug,ct);
    }
    private (RecruitmentService Service,RecruitmentWorkflowModel Page,RecruitmentSecurity Security) HrServices(HrmsDbContext db,Scenario s,long actor,long? configurationAdmin=null)
    {
        var http=new FixedHttpContext{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier,actor.ToString()),new(CompanyClaims.CompanyId,s.Company.ToString()),new(ClaimTypes.Role,"HR_MANAGER")],"test"))}};
        var company=new CurrentCompanyContext(http);var nav=new HrNavigation(configurationAdmin??s.Second);var clock=new CompanyTimeService(db,company);var audit=new HrmsAuditWriter(db,http);
        var lifecycle=new EmployeeLifecycleService(db,audit,http,company,new SystemParameterService(db,company));
        var security=new RecruitmentSecurity(db,nav,http,company,new CompanyContextService(db));
        var settings=new RecruitmentSettings(db,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Recruitment:PublicBaseUrl"]="https://hrms.invalid.test"}).Build());
        var personal=PersonalDataProtector.CreateForStandaloneVerifier(protection,new HostEnvironment());
        var service=new RecruitmentService(db,lifecycle,audit,personal,null!,security,new RecruitmentMessaging(db,protection,settings,templates:EmailTemplateTestSetup.Renderer(db)),settings,clock);
        var page=new RecruitmentWorkflowModel(db,service,security,nav,clock,settings){Section="requisitions",PageContext=new PageContext{HttpContext=http.HttpContext}};
        return(service,page,security);
    }
    private static Task<RequisitionHrRoute> HrRoute(HrmsDbContext db,long id)=>db.Set<RequisitionHrRoute>().AsNoTracking().SingleAsync(x=>x.RequisitionId==id);
    private async Task HrAction(HrmsDbContext db,Scenario s,long actor,long id,string action,decimal? min=null,decimal? max=null,string? reason="Fictional decision reason",long? reassign=null)
    {
        var r=await Request(db,id);
        if(actor==s.Second&&action is "approve" or "return-hr")actor=r.SecondApproverId!.Value;
        await HrServices(db,s,actor).Service.RequisitionAsync(new(){Id=id,RowVersion=Version(r.RowVersion),Action=action,ApprovalComment=reason,NewReviewerId=reassign,
            ReviewNotes="Private HR notes",ReassignmentReason=action=="reassign"?reason:null,Vacancy=new(){SalaryMinimum=min,SalaryMaximum=max,Title="FORGED LOCKED TITLE"}},default);
    }
    private async Task<long> AddAlternate(HrmsDbContext db,Scenario s)
    {
        var id=s.Company+10;
        db.Employees.Add(new(){Id=id,CompanyId=s.Company,FullName="Alternate HR",EmployeeNo="ALT"+id,IsActive=true});
        db.Users.Add(new(){Id=id,EmployeeId=id,Email="alternate"+id+"@invalid.test",PasswordHash="unused",IsActive=true,CreatedAt=DateTimeOffset.UtcNow});
        var role=await db.Roles.SingleAsync(r=>r.RoleCode=="HR_MANAGER");db.UserRoles.Add(new(){UserId=id,RoleId=role.Id,ValidFrom=new(2000,1,1)});
        await db.SaveChangesAsync();return id;
    }

    [Fact] public Task HrReview_automatic_assignment_ignores_forged_ids_and_creates_only_after_management_approval()=>WithHrReview(async(db,s)=>{
        var input=CombinedInput(s);input.FirstApproverId=s.First;input.SecondApproverId=s.Hr;
        var service=HrServices(db,s,s.First).Service;var id=await service.RequisitionAsync(input,default);
        Assert.Equal(id,await service.RequisitionAsync(input,default));var r=await Request(db,id);Assert.Equal(s.Hr,r.FirstApproverId);
        Assert.Equal("PENDING_HR",(await HrRoute(db,id)).Stage);Assert.False(await db.Set<JobVacancy>().AnyAsync(v=>v.RequisitionId==id));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Second,id,"approve"));
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>HrAction(db,s,s.Hr,id,"hr-complete"));
        await HrAction(db,s,s.Hr,id,"hr-save",3000,null);Assert.Equal("PENDING_HR",(await HrRoute(db,id)).Stage);
        await HrAction(db,s,s.Hr,id,"hr-complete",3000,6000);Assert.Equal("PENDING_MANAGEMENT",(await HrRoute(db,id)).Stage);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Hr,id,"hr-save",3000,7000));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Second,id,"approve",4000,8000));
        await HrAction(db,s,s.Second,id,"approve");var vacancy=await db.Set<JobVacancy>().AsNoTracking().SingleAsync(v=>v.RequisitionId==id);
        Assert.False(vacancy.IsActive);Assert.Equal(s.Ref["VACANCY_STATUS:DRAFT"],vacancy.StatusId);Assert.Equal(3000m,vacancy.SalaryMinimum);Assert.Equal(2,vacancy.Openings);
        Assert.Equal("Combined test vacancy",vacancy.Title);Assert.Single(await db.Set<JobRequisitionApproval>().Where(a=>a.RequisitionId==id).ToListAsync());
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Second,id,"approve"));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.CreatePublicVacancyTokenAsync(vacancy.Id,protection,default));
    });

    [Fact] public Task HrReview_missing_rule_allows_incomplete_draft_but_blocks_submission_atomically()=>WithHrReview(async(db,s)=>{
        var rule=await db.Set<RequisitionHrRule>().SingleAsync(x=>x.CompanyId==s.Company);rule.IsActive=false;await db.SaveChangesAsync();
        var service=HrServices(db,s,s.First).Service;
        var id=await service.RequisitionAsync(new(){CreationKey=Guid.NewGuid(),Action="save"},default);
        Assert.Equal("DRAFT",(await HrRoute(db,id)).Stage);
        var input=CombinedInput(s);input.Id=id;input.RowVersion=Version((await Request(db,id)).RowVersion);
        Assert.Contains("No HR review route",(await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>service.RequisitionAsync(input,default))).Message);
        Assert.Null((await Request(db,id)).PositionId);Assert.Equal("DRAFT",(await HrRoute(db,id)).Stage);
    });

    [Fact] public Task HrReview_department_override_alternate_and_self_review_are_validated()=>WithHrReview(async(db,s)=>{
        var alternate=await AddAlternate(db,s);
        db.Add(new RequisitionHrRule{CompanyId=s.Company,DepartmentId=s.Company,ReviewerUserId=alternate,AlternateUserId=s.Hr,CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        var assignment=await HrServices(db,s,s.First).Service.ResolveHrReviewerAsync(s.Position,s.First,s.Second,default);Assert.Equal(alternate,assignment.ReviewerId);
        assignment=await HrServices(db,s,alternate).Service.ResolveHrReviewerAsync(s.Position,alternate,s.Second,default);Assert.Equal(s.Hr,assignment.ReviewerId);
        var user=await db.Users.SingleAsync(u=>u.Id==alternate);user.IsActive=false;await db.SaveChangesAsync();
        assignment=await HrServices(db,s,s.First).Service.ResolveHrReviewerAsync(s.Position,s.First,s.Second,default);Assert.Equal(s.Hr,assignment.ReviewerId);
        assignment=await HrServices(db,s,s.Hr).Service.ResolveHrReviewerAsync(s.Position,s.Hr,s.Second,default);Assert.NotNull(assignment.Issue);
    });

    [Fact] public Task HrReview_unassigned_HR_cross_company_and_nonHR_cannot_review_or_edit_salary()=>WithHrReview(async(db,s)=>{
        var alternate=await AddAlternate(db,s);var id=await HrServices(db,s,s.First).Service.RequisitionAsync(CombinedInput(s),default);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,alternate,id,"hr-complete",1000,2000));
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.First,id,"hr-save",1000,2000));
        var other=await SeedCombinedRequisition(db);var r=await Request(db,id);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrServices(db,other,other.Hr).Service.RequisitionAsync(new(){Id=id,RowVersion=Version(r.RowVersion),Action="reject",ApprovalComment="Cross-company"},default));
        var forged=CombinedInput(s);forged.Vacancy.SalaryMinimum=1234;
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>HrServices(db,s,s.First).Service.RequisitionAsync(forged,default));
        Assert.False(await db.Set<RequisitionVacancyDraft>().AnyAsync(d=>d.CompanyId==s.Company&&d.CreationKey==forged.CreationKey));
    });

    [Fact] public Task HrReview_return_resubmit_and_rejection_do_not_require_salary_and_keep_history()=>WithHrReview(async(db,s)=>{
        var input=CombinedInput(s);var service=HrServices(db,s,s.First).Service;var id=await service.RequisitionAsync(input,default);
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>HrAction(db,s,s.Hr,id,"hr-return",reason:""));
        await HrAction(db,s,s.Hr,id,"hr-save",3000,6000);
        await HrAction(db,s,s.Hr,id,"hr-return");Assert.Equal("RETURNED",(await HrRoute(db,id)).Stage);
        input.Id=id;input.RowVersion=Version((await Request(db,id)).RowVersion);input.Notes="Corrected requester details";
        await service.RequisitionAsync(input,default);Assert.Equal(2,(await HrRoute(db,id)).Revision);Assert.Null((await HrRoute(db,id)).ReviewedAt);
        var hidden=await service.RequisitionVacancyAsync(id,default);Assert.Null(hidden.Details!.SalaryMinimum);
        Assert.Equal(3000m,(await HrServices(db,s,s.Hr).Service.RequisitionVacancyAsync(id,default)).Details!.SalaryMinimum);
        await HrAction(db,s,s.Hr,id,"reject");Assert.Equal("REJECTED",(await HrRoute(db,id)).Stage);
        Assert.True(await db.Set<RequisitionHrEvent>().AnyAsync(x=>x.RequisitionId==id&&x.Action=="hr-return"&&x.Revision==1));
        Assert.False(await db.Set<JobVacancy>().AnyAsync(v=>v.RequisitionId==id));
        input.RowVersion=Version((await Request(db,id)).RowVersion);await Assert.ThrowsAsync<EmployeeRuleException>(()=>service.RequisitionAsync(input,default));
    });

    [Fact] public Task HrReview_requester_with_configuration_rights_cannot_reassign_own_request()=>WithHrReview(async(db,s)=>{
        var alternate=await AddAlternate(db,s);
        var requester=HrServices(db,s,s.First,configurationAdmin:s.First);
        var id=await requester.Service.RequisitionAsync(CombinedInput(s),default);
        Assert.IsType<PageResult>(await requester.Page.OnGetAsync(id,default));
        Assert.True(requester.Page.CanConfigureHrReview);Assert.False(requester.Page.CanReassignHr);
        Assert.False(requester.Page.CanReviewHr);Assert.False(requester.Page.CanApproveManagement);
        var request=await Request(db,id);
        var error=await Assert.ThrowsAsync<EmployeeRuleException>(()=>requester.Service.RequisitionAsync(new(){Id=id,
            RowVersion=Version(request.RowVersion),Action="reassign",NewReviewerId=alternate,ReassignmentReason="Own request override"},default));
        Assert.Contains("own requisition",error.Message);
        Assert.Equal(s.Hr,(await HrRoute(db,id)).ReviewerUserId);
        Assert.False(await db.Set<RequisitionHrEvent>().AnyAsync(e=>e.RequisitionId==id&&e.Action=="reassign"));
        var administrator=HrServices(db,s,s.Second);
        Assert.IsType<PageResult>(await administrator.Page.OnGetAsync(id,default));Assert.True(administrator.Page.CanReassignHr);
        await HrAction(db,s,s.Second,id,"reassign",reassign:alternate);
        Assert.Equal(alternate,(await HrRoute(db,id)).ReviewerUserId);
        Assert.Equal("Fictional decision reason",(await db.Set<RequisitionHrEvent>().SingleAsync(e=>e.RequisitionId==id&&e.Action=="reassign")).Reason);
    });

    [Fact] public Task HrReview_configuration_changes_do_not_reroute_pending_and_reassignment_is_audited()=>WithHrReview(async(db,s)=>{
        var alternate=await AddAlternate(db,s);var id=await HrServices(db,s,s.First).Service.RequisitionAsync(CombinedInput(s),default);
        var rule=await db.Set<RequisitionHrRule>().AsNoTracking().SingleAsync(x=>x.CompanyId==s.Company);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrServices(db,s,s.Hr).Service.SaveHrRuleAsync(rule.Id,Version(rule.RowVersion),null,alternate,null,true,default));
        await HrServices(db,s,s.Second).Service.SaveHrRuleAsync(rule.Id,Version(rule.RowVersion),null,alternate,null,true,default);
        Assert.Equal(s.Hr,(await HrRoute(db,id)).ReviewerUserId);Assert.Equal(1,(await HrRoute(db,id)).RuleVersion);
        var user=await db.Users.SingleAsync(u=>u.Id==s.Hr);user.IsActive=false;await db.SaveChangesAsync();
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Hr,id,"reject"));
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>HrAction(db,s,s.Second,id,"reassign",reason:"",reassign:alternate));
        await HrAction(db,s,s.Second,id,"reassign",reassign:alternate);
        var evt=await db.Set<RequisitionHrEvent>().SingleAsync(e=>e.RequisitionId==id&&e.Action=="reassign");Assert.Equal(s.Hr,evt.PreviousReviewerUserId);Assert.Equal(alternate,evt.ReviewerUserId);
        await HrAction(db,s,alternate,id,"hr-complete",3000,6000);
    });

    [Fact] public Task HrReview_management_return_invalidates_review_and_requires_HR_to_forward_again()=>WithHrReview(async(db,s)=>{
        var id=await HrServices(db,s,s.First).Service.RequisitionAsync(CombinedInput(s),default);await HrAction(db,s,s.Hr,id,"hr-complete",3000,6000);
        await HrAction(db,s,s.Second,id,"return-hr");Assert.Null((await HrRoute(db,id)).ReviewedAt);Assert.Equal(2,(await HrRoute(db,id)).Revision);
        await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Second,id,"approve"));
        await HrAction(db,s,s.Hr,id,"hr-complete",3000,6500);await HrAction(db,s,s.Second,id,"approve");
        Assert.Equal(6500m,(await db.Set<JobVacancy>().SingleAsync(v=>v.RequisitionId==id)).SalaryMaximum);
    });

    [Fact] public Task HrReview_HR_requesters_cannot_enter_or_view_salary_before_the_review_checkpoint()=>WithHrReview(async(db,s)=>{
        var reviewer=await AddAlternate(db,s);
        var rule=await db.Set<RequisitionHrRule>().SingleAsync(r=>r.CompanyId==s.Company);
        rule.ReviewerUserId=reviewer;await db.SaveChangesAsync();
        var requester=HrServices(db,s,s.Hr);
        var page=requester.Page;page.Mode="add";
        Assert.IsType<PageResult>(await page.OnGetAsync(null,default));Assert.False(page.ShowRequisitionSalaryFields);
        var input=CombinedInput(s);input.Action="save";input.Vacancy.SalaryMinimum=3000;input.Vacancy.SalaryMaximum=6000;
        var error=await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>requester.Service.RequisitionAsync(input,default));
        Assert.Contains("during HR review",error.Message);
        Assert.False(await db.Set<RequisitionVacancyDraft>().AnyAsync(d=>d.CompanyId==s.Company));
        input.Vacancy.SalaryMinimum=input.Vacancy.SalaryMaximum=null;
        var id=await requester.Service.RequisitionAsync(input,default);
        page=HrServices(db,s,s.Hr).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.False(page.ShowRequisitionSalaryFields);
        input.Id=id;input.Action="submit";input.RowVersion=Version((await Request(db,id)).RowVersion);
        input.Vacancy.SalaryMinimum=3000;input.Vacancy.SalaryMaximum=6000;
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>requester.Service.RequisitionAsync(input,default));
        Assert.Equal("DRAFT",(await HrRoute(db,id)).Stage);
        input.Vacancy.SalaryMinimum=input.Vacancy.SalaryMaximum=null;
        await requester.Service.RequisitionAsync(input,default);
        page=HrServices(db,s,reviewer).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.True(page.ShowRequisitionSalaryFields);Assert.True(page.CanReviewHr);
        await HrAction(db,s,reviewer,id,"hr-complete",3000,6000);
        var management=(await Request(db,id)).SecondApproverId!.Value;
        page=HrServices(db,s,management).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.True(page.ShowRequisitionSalaryFields);Assert.False(page.CanReviewHr);
        await HrAction(db,s,management,id,"return-hr");
        page=HrServices(db,s,reviewer).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.True(page.CanReviewHr);
        await HrAction(db,s,reviewer,id,"hr-return");
        page=HrServices(db,s,s.Hr).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.False(page.ShowRequisitionSalaryFields);Assert.Null(page.Input.Vacancy.SalaryMinimum);
        Assert.Null((await requester.Service.RequisitionVacancyAsync(id,default)).Details!.SalaryMinimum);
        input.RowVersion=Version((await Request(db,id)).RowVersion);
        await requester.Service.RequisitionAsync(input,default);
        Assert.Equal(3000m,(await HrServices(db,s,reviewer).Service.RequisitionVacancyAsync(id,default)).Details!.SalaryMinimum);
    });

    [Fact] public Task HrReview_page_shows_assigned_reviewer_and_correct_stage_permissions()=>WithHrReview(async(db,s)=>{
        var id=await HrServices(db,s,s.First).Service.RequisitionAsync(CombinedInput(s),default);
        var page=HrServices(db,s,s.First).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.True(page.UseHrReview);Assert.False(page.CanViewSalary);Assert.False(page.CanReviewHr);Assert.Contains("Test member",page.HrReviewerName);
        page=HrServices(db,s,s.Hr).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.True(page.CanReviewHr);Assert.True(page.CanCompleteSalary);Assert.False(page.CanConfigureHrReview);
        Assert.Equal(2,page.RequisitionActiveStep);
        await HrAction(db,s,s.Hr,id,"hr-complete",3000,6000);
        var r=await Request(db,id);page=HrServices(db,s,r.SecondApproverId!.Value).Page;Assert.IsType<PageResult>(await page.OnGetAsync(id,default));Assert.True(page.CanViewSalary);Assert.True(page.CanApproveManagement);Assert.False(page.CanReviewHr);Assert.Equal(3,page.RequisitionActiveStep);
    });

    [Fact] public Task HrReview_inbox_deduplicates_parent_and_route_events_and_tracks_current_assignee()=>WithHrReview(async(db,s)=>{
        var id=await HrServices(db,s,s.First).Service.RequisitionAsync(CombinedInput(s),default);
        var route=await HrRoute(db,id);
        var access=new NotificationAccess(db,new HrNavigation(s.Second),new CompanyContextService(db));
        var router=new NotificationRouter(db,access);
        async Task RouteEvents()
        {
            var events=await db.NotificationEvents.Where(e=>e.EntityType==nameof(JobRequisition)&&e.EntityId==id
                ||e.EntityType==nameof(RequisitionHrRoute)&&e.EntityId==route.Id).OrderBy(e=>e.Id).ToListAsync();
            foreach(var e in events){await router.RouteAsync(e,default);await db.SaveChangesAsync();}
        }
        await RouteEvents();await RouteEvents();
        var first=await db.NotificationRecipients.SingleAsync(n=>n.EntityType==nameof(JobRequisition)&&n.EntityId==id);
        Assert.Equal(s.Hr,first.UserId);Assert.Equal("PENDING_HR:1",first.State);Assert.True(await access.IsOpenAsync(first,default));
        await HrAction(db,s,s.Hr,id,"hr-complete",3000,6000);await RouteEvents();
        Assert.False(await access.IsOpenAsync(first,default));
        var management=await db.NotificationRecipients.SingleAsync(n=>n.EntityType==nameof(JobRequisition)&&n.EntityId==id&&n.State=="PENDING_MANAGEMENT:1");
        Assert.Equal((await Request(db,id)).SecondApproverId,management.UserId);Assert.True(await access.IsOpenAsync(management,default));
        await HrAction(db,s,s.Second,id,"return-hr");await RouteEvents();
        Assert.False(await access.IsOpenAsync(management,default));
        var returned=await db.NotificationRecipients.SingleAsync(n=>n.EntityType==nameof(JobRequisition)&&n.EntityId==id&&n.State=="PENDING_HR:2");
        Assert.Equal(s.Hr,returned.UserId);Assert.True(await access.IsOpenAsync(returned,default));
        Assert.Equal(3,await db.NotificationRecipients.CountAsync(n=>n.EntityType==nameof(JobRequisition)&&n.EntityId==id));
        Assert.False(await db.NotificationDeliveries.AnyAsync(d=>d.Channel=="EMAIL"&&db.NotificationRecipients.Any(n=>n.Id==d.RecipientId&&n.EntityType==nameof(JobRequisition)&&n.EntityId==id)));
    });

    [Fact] public Task HrReview_activation_preserves_legacy_submitted_requests()=>WithHrReview(async(db,s)=>{
        // Existing requests have no route sidecar and must keep their saved approvers.
        var legacy=new JobRequisition{CompanyId=s.Company,RequisitionNo="LEGACY-"+s.Company,PositionId=s.Position,DepartmentId=s.Company,
            Headcount=1,ReasonId=s.Ref["REQUISITION_REASON:NEW_POSITION"],StatusId=s.Ref["REQUISITION_STATUS:SUBMITTED"],
            CreatedBy=s.First,RequestedByEmployeeId=s.First,FirstApproverId=s.Hr,SecondApproverId=s.Second,ApprovalLevels=2,Justification="Legacy request"};
        db.Add(legacy);await db.SaveChangesAsync();
        await HrServices(db,s,s.Hr).Service.RequisitionAsync(new(){Id=legacy.Id,RowVersion=Version(legacy.RowVersion),Action="approve",ApprovalComment="Legacy first approval"},default);
        Assert.True(await db.Set<JobRequisitionApproval>().AnyAsync(a=>a.RequisitionId==legacy.Id&&a.LevelNo==1&&a.Decision=="APPROVED"));
        Assert.False(await db.Set<RequisitionHrRoute>().AnyAsync(r=>r.RequisitionId==legacy.Id));
        var page=HrServices(db,s,s.Hr).Page;Assert.IsType<PageResult>(await page.OnGetAsync(legacy.Id,default));Assert.False(page.UseHrReview);
    });

    [Fact] public Task HrReview_salary_validation_and_notification_capture_are_stage_specific()=>WithHrReview(async(db,s)=>{
        var input=CombinedInput(s);var service=HrServices(db,s,s.First).Service;var id=await service.RequisitionAsync(input,default);
        var mails=await db.Set<RecruitmentEmail>().CountAsync(m=>m.CompanyId==s.Company);await service.RequisitionAsync(input,default);Assert.Equal(mails,await db.Set<RecruitmentEmail>().CountAsync(m=>m.CompanyId==s.Company));
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>HrAction(db,s,s.Hr,id,"hr-save",-1,2000));
        await Assert.ThrowsAsync<RecruitmentFieldRuleException>(()=>HrAction(db,s,s.Hr,id,"hr-complete",5000,2000));
        await HrAction(db,s,s.Hr,id,"hr-complete",3000,6000);
        Assert.True(await db.NotificationEvents.AnyAsync(e=>e.EntityType==nameof(RequisitionHrRoute)&&e.State=="PENDING_MANAGEMENT:1"));
        Assert.True(await db.Set<RecruitmentEmail>().AnyAsync(m=>m.CompanyId==s.Company&&m.DeduplicationKey.Contains(":hr-complete:")));
        var count=await db.Set<RecruitmentEmail>().CountAsync(m=>m.CompanyId==s.Company);await Assert.ThrowsAsync<EmployeeRuleException>(()=>HrAction(db,s,s.Hr,id,"hr-complete",3000,6000));Assert.Equal(count,await db.Set<RecruitmentEmail>().CountAsync(m=>m.CompanyId==s.Company));
    });
}
