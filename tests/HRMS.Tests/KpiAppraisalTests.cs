using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace HRMS.Tests;

public sealed partial class CompanyScopedAuthorizationTests
{
    private async Task KpiSchema()
    {
        await DeployAsync();await using var db=fixture.NewContext();
        if(await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.kpi_workflow_migrations','U') IS NULL THEN 0 ELSE 1 END AS Value").SingleAsync()==1)return;
        var parent=await db.Modules.SingleOrDefaultAsync(m=>m.ModuleCode=="APPRAISAL")??new Module{ModuleCode="APPRAISAL",ModuleName="KPI & Appraisal",ModuleType="GROUP",WorkspaceScope="COMPANY",IsActive=true};if(parent.Id==0){db.Add(parent);await db.SaveChangesAsync();}
        foreach(var slug in AppraisalAuthorization.Slugs)
            if(!await db.Modules.AnyAsync(m=>m.RouteSlug==slug))db.Add(new Module{ModuleCode=slug.Replace('-','_').ToUpperInvariant(),ModuleName=System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(slug.Replace('-',' ')).Replace("Kpi","KPI"),RouteSlug=slug,ParentModuleId=parent.Id,ModuleType="PAGE",WorkspaceScope="COMPANY",DataScope=AppraisalAuthorization.IsOwn(slug)?"SELF":AppraisalAuthorization.IsTeam(slug)?"TEAM":"COMPANY",IsActive=true,SupportsCreate=true,SupportsEdit=true,SupportsApprove=true,SupportsExport=true});
        foreach(var (type,codes) in new[]{("APPRAISAL_STATUS",new[]{"DRAFT","SUBMITTED","HR_REVIEW","COMPLETED"}),("APPRAISAL_FORM_STATUS",new[]{"DRAFT","PUBLISHED","ARCHIVED"})})
        {
            var t=await db.ReferenceTypes.SingleOrDefaultAsync(t=>t.TypeCode==type)??new ReferenceType{TypeCode=type,Name=type,IsActive=true};if(t.Id==0){db.Add(t);await db.SaveChangesAsync();}
            foreach(var code in codes)if(!await db.ReferenceValues.AnyAsync(v=>v.ReferenceTypeId==t.Id&&v.ValueCode==code))db.Add(new ReferenceValue{ReferenceTypeId=t.Id,ValueCode=code,ValueName=code,IsActive=true});
        }
        await db.SaveChangesAsync();await db.Database.OpenConnectionAsync();await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveKpiAppraisal',@value=1;");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/143_KpiAppraisalWorkflow.sql")));
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveAppraisalFinalizer',@value=1;");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/147_AppraisalAssignedHr.sql")));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/148_VerifyAppraisalAssignedHr.sql")));
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCorporateKpiStrategy',@value=1;");
        var migration = Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(migration, "175_CorporateKpiStrategy.sql")));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(migration, "176_VerifyCorporateKpiStrategy.sql")));
        var releaseMigration = await File.ReadAllTextAsync(Path.Combine(migration, "212_AppraisalResultRelease.sql"));
        await db.Database.ExecuteSqlRawAsync(releaseMigration);
        await db.Database.ExecuteSqlRawAsync(releaseMigration);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(migration, "213_AppraisalCycleManagers.sql")));
    }
    private sealed record KpiScenario(long Company,long OtherCompany,long Role,long Employee,long Manager,long Hr,long EmployeeUser,long ManagerUser,long HrUser);
    private async Task<KpiScenario> KpiSeed()
    {
        await KpiSchema();await using var db=fixture.NewScopedContext();
        var a=Company("KPI");var b=Company("OTHERKPI");var role=new Role{RoleCode="KPI_"+Guid.NewGuid().ToString("N"),RoleName="Synthetic KPI permissions",IsActive=true};db.AddRange(a,b,role);await db.SaveChangesAsync();
        var es=new[]{new Employee{CompanyId=a.Id,FullName="Fictional KPI employee",EmployeeNo=Guid.NewGuid().ToString("N"),IsActive=true},new Employee{CompanyId=a.Id,FullName="Fictional KPI manager",EmployeeNo=Guid.NewGuid().ToString("N"),IsActive=true},new Employee{CompanyId=a.Id,FullName="Fictional independent HR",EmployeeNo=Guid.NewGuid().ToString("N"),IsActive=true}};db.AddRange(es);await db.SaveChangesAsync();
        var us=es.Select(e=>new UserAccount{EmployeeId=e.Id,Email=Guid.NewGuid()+"@example.invalid",PasswordHash="not-used",IsActive=true}).ToArray();db.AddRange(us);await db.SaveChangesAsync();
        foreach(var u in us)db.Add(new UserRole{UserId=u.Id,RoleId=role.Id,CompanyId=a.Id,ValidFrom=Today.AddDays(-2),IsPrimary=true});
        var modules=await db.Modules.Where(m=>AppraisalAuthorization.Slugs.Contains(m.RouteSlug!)).ToListAsync();
        foreach(var m in modules)db.Add(new RoleModulePermission{RoleId=role.Id,ModuleId=m.Id,CompanyId=a.Id,CanView=true,CanCreate=true,CanEdit=true,CanApprove=true,CanExport=true,CanViewSensitive=true});
        foreach(var action in await db.ModuleActions.Where(x=>modules.Select(m=>m.Id).Contains(x.ModuleId)).ToListAsync())db.Add(new RoleModuleActionPermission{RoleId=role.Id,ModuleActionId=action.Id,CompanyId=a.Id,IsAllowed=true});
        await db.SaveChangesAsync();return new(a.Id,b.Id,role.Id,es[0].Id,es[1].Id,es[2].Id,us[0].Id,us[1].Id,us[2].Id);
    }
    private sealed class KpiFixedHttp : IHttpContextAccessor { public HttpContext? HttpContext {get;set;} }
    private AppraisalService KpiService(HrmsDbContext db,long user,long company,out IHttpContextAccessor http,bool enabled=true)
    {
        http=new KpiFixedHttp { HttpContext=Http(user,company).HttpContext };var companies=new CompanyContextService(db);var time=new CompanyTimeService(db,new CurrentCompanyContext(http));
        return new(db,new AppraisalAuthorization(db,http,companies,time),new HrmsAuditWriter(db,http),new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"KpiAppraisal:Enabled",enabled.ToString()}}).Build(),time);
    }
    private static AppraisalEdit KpiTemplate()=>new(){Code=Guid.NewGuid().ToString("N"),Name="Fictional configurable template",Sections=[new(){Name="Goals",Kind="KPI",Weight=60},new(){Name="Competencies",Kind="RATING",Weight=40,Criteria=[new(){Name="Quality",Guidance="0 no demonstrated result; 5 consistently meets all criteria",Weight=100,Minimum=0,Maximum=5}]}]};
    private async Task<(long Template,long Cycle,long Appraisal)> KpiAssign(KpiScenario s)
    {
        await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);
        var template=await hr.ExecuteAsync("appraisal-cycles","save-template",KpiTemplate());
        var v=await db.Set<AppraisalFormVersion>().SingleAsync(v=>v.Id==template);
        await hr.ExecuteAsync("appraisal-cycles","publish-template",new(){Id=v.Id,Version=Convert.ToBase64String(v.RowVersion),Reason="Approved synthetic scoring"});
        var cycle=await hr.ExecuteAsync("appraisal-cycles","save-cycle",new(){Name="Fictional annual cycle",Code=Guid.NewGuid().ToString("N"),TemplateVersionId=template,SetCycleManagers=true,CycleManagerIds=[s.ManagerUser,s.HrUser],PeriodStart=Today,PeriodEnd=Today.AddDays(30),GoalsDue=Today.AddDays(2),SelfDue=Today.AddDays(30),ManagerDue=Today.AddDays(35),FinalizationDue=Today.AddDays(40)});
        var c=await db.Set<AppraisalCycle>().SingleAsync(c=>c.Id==cycle);
        var open = new AppraisalEdit { Id = cycle, Version = Convert.ToBase64String(c.RowVersion), Reason = "Open synthetic cycle" };
        var employee = KpiService(db, s.EmployeeUser, s.Company, out _);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => employee.ExecuteAsync("appraisal-cycles", "open-cycle", open));
        var delegateManager = KpiService(db, s.ManagerUser, s.Company, out _);
        await delegateManager.ExecuteAsync("appraisal-cycles", "open-cycle", open);
        c=await db.Set<AppraisalCycle>().SingleAsync(c=>c.Id==cycle);
        var appraisal=await hr.ExecuteAsync("appraisal-cycles","assign",new(){CycleId=cycle,Version=Convert.ToBase64String(c.RowVersion),EmployeeId=s.Employee,ReviewerId=s.Manager});
        return(template,cycle,appraisal);
    }
    private static async Task<AppraisalEdit> KpiEdit(HrmsDbContext db,long id)=>new(){Id=id,Version=Convert.ToBase64String((await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==id)).RowVersion),Reason="Synthetic workflow decision"};
    [Fact]
    public async Task Kpi_full_workflow_preserves_individual_attribution_confidentiality_scores_and_history()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);
        var employee=KpiService(db,s.EmployeeUser,s.Company,out _);var draft=await KpiEdit(db,ids.Appraisal);var section=await db.Set<AppraisalFormSection>().SingleAsync(x=>x.FormVersionId==ids.Template&&x.Kind=="KPI");
        draft.Name="Resolve service requests";draft.SectionId=section.Id;draft.Direction="HIGHER";draft.Target=10;draft.Weight=100;draft.DueDate=Today.AddDays(20);
        await employee.ExecuteAsync("my-scorecard","save-goal",draft);
        var scorecard = Assert.Single((await employee.ListAsync("my-scorecard",null,null,null,1)).Rows);
        Assert.Equal(1,scorecard.GoalCount);Assert.Equal(100m,scorecard.GoalWeight);
        var goalOverview = await employee.MyScorecardOverviewAsync(Today, default);
        Assert.Equal(ids.Appraisal, goalOverview.Next?.Id);
        var nextDeadline = Assert.Single(goalOverview.UpcomingDeadlines);
        Assert.Equal(ids.Appraisal, nextDeadline.Id);
        Assert.Equal(Today.AddDays(2), nextDeadline.Due);
        Assert.Equal(0, goalOverview.GoalsAgreed);
        Assert.Equal(100m, goalOverview.WeightAllocated);
        var goalFilter = await employee.ReviewRegisterAsync("my-scorecard", null, null, "GOALS", 1,
            new(Today, "action", "deadline", false, 25), true, default);
        Assert.Equal(ids.Appraisal, Assert.Single(goalFilter.Rows).Id);
        Assert.True(Assert.Single(goalFilter.Facets).Actionable);
        Assert.Empty((await employee.ListAsync("self-assessment",null,null,null,1)).Rows);
        var reviewerQueue = KpiService(db,s.ManagerUser,s.Company,out _);
        Assert.Empty((await reviewerQueue.ListAsync("review-subordinates",null,null,null,1)).Rows);
        await employee.ExecuteAsync("my-scorecard","submit-goals",await KpiEdit(db,ids.Appraisal));
        Assert.Single((await reviewerQueue.ListAsync("review-subordinates",null,null,null,1)).Rows);
        var manager=KpiService(db,s.ManagerUser,s.Company,out _);await manager.ExecuteAsync("team-appraisals","agree-goals",await KpiEdit(db,ids.Appraisal));
        Assert.Empty((await reviewerQueue.ListAsync("review-subordinates",null,null,null,1)).Rows);
        Assert.Single((await employee.ListAsync("self-assessment",null,null,null,1)).Rows);
        var goal=await db.Set<AppraisalGoalVersion>().SingleAsync(g=>g.GoalId==db.Set<AppraisalGoal>().Where(x=>x.AppraisalId==ids.Appraisal).Select(x=>x.Id).First());
        var criterion=await db.Set<AppraisalCriterion>().SingleAsync(c=>c.FormVersionId==ids.Template&&c.CriterionKind=="RATING");
        var self=await KpiEdit(db,ids.Appraisal);self.Inputs=[new(){GoalVersionId=goal.Id,Value=10},new(){CriterionId=criterion.Id,Value=5}];self.Comments="Employee reflection";
        await employee.ExecuteAsync("my-appraisal","submit-self",self);
        var mi=await KpiEdit(db,ids.Appraisal);mi.Inputs=[new(){GoalVersionId=goal.Id,Value=8},new(){CriterionId=criterion.Id,Value=4}];mi.Comments="Manager feedback awaiting release";
        await manager.ExecuteAsync("staff-scorecard","submit-manager",mi);
        var hr=KpiService(db,s.HrUser,s.Company,out _);var privateNote=await KpiEdit(db,ids.Appraisal);privateNote.Comments="PRIVATE HR narrative must not leak";await hr.ExecuteAsync("staff-scorecard","private-note",privateNote);
        var before=await employee.DetailAsync("my-appraisal",ids.Appraisal);Assert.Null(before.PrivateNote);Assert.Null(before.ManagerComments);Assert.Empty(before.ManagerInputs);Assert.Null(before.ReleasedScore);
        Assert.Empty(await employee.MyScorecardFeedbackAsync([ids.Appraisal], default));
        var selfApproval=await KpiEdit(db,ids.Appraisal);await Assert.ThrowsAsync<AppraisalRuleException>(()=>manager.ExecuteAsync("staff-scorecard","finalize",selfApproval));
        var assignment=await KpiEdit(db,ids.Appraisal);assignment.HrFinalizerId=s.Hr;await hr.ExecuteAsync("appraisal-cycles","assign-finalizer",assignment);
        await Assert.ThrowsAsync<AppraisalRuleException>(async () => await hr.ExecuteAsync(
            "staff-scorecard", "release-result", await KpiEdit(db, ids.Appraisal)));
        var final=await KpiEdit(db,ids.Appraisal);final.Comments="Released development feedback";await hr.ExecuteAsync("staff-scorecard","finalize",final);
        var participant=Assert.Single(await hr.ParticipantsAsync("appraisal-cycles",ids.Cycle));Assert.Equal(s.Hr,participant.AssignedHrId);Assert.Equal("Fictional independent HR",participant.FinalizedByName);Assert.NotNull(participant.FinalizedAt);
        // Retrying the same committed operation creates no extra snapshot/history.
        var history=await db.Set<AppraisalStatusHistory>().CountAsync(x=>x.AppraisalId==ids.Appraisal);await hr.ExecuteAsync("staff-scorecard","finalize",final);Assert.Equal(history,await db.Set<AppraisalStatusHistory>().CountAsync(x=>x.AppraisalId==ids.Appraisal));
        var pending = await employee.DetailAsync("my-appraisal", ids.Appraisal);
        Assert.Equal("FINALIZED", pending.State);
        Assert.Null(pending.ReleasedAt);
        Assert.Null(pending.ReleasedScore);
        Assert.Null(pending.FinalFeedback);
        Assert.Empty(pending.ReleasedVersions);
        Assert.Null((await employee.DetailAsync("staff-scorecard", ids.Appraisal)).ReleasedScore);
        Assert.Empty(await employee.MyScorecardFeedbackAsync([ids.Appraisal], default));
        await Assert.ThrowsAsync<AppraisalRuleException>(async () => await employee.ExecuteAsync(
            "my-appraisal", "acknowledge", await KpiEdit(db, ids.Appraisal)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await employee.ExecuteAsync(
            "my-appraisal", "release-result", await KpiEdit(db, ids.Appraisal)));
        var release = await KpiEdit(db, ids.Appraisal);
        await hr.ExecuteAsync("staff-scorecard", "release-result", release);
        await hr.ExecuteAsync("staff-scorecard", "release-result", release);
        Assert.Equal(1, await db.Set<AppraisalReviewVersion>().CountAsync(v => v.AppraisalId == ids.Appraisal && v.Kind == "RELEASE"));
        var after=await employee.DetailAsync("my-appraisal",ids.Appraisal);Assert.Equal(80,after.ReleasedScore);Assert.Null(after.PrivateNote);Assert.DoesNotContain("PRIVATE HR",System.Text.Json.JsonSerializer.Serialize(after));Assert.Contains("Manager feedback",after.ReleasedVersions.First(x=>x.Kind=="FINAL").PayloadJson);
        Assert.Equal(mi.Comments, (await employee.MyScorecardFeedbackAsync([ids.Appraisal], default))[ids.Appraisal]);
        Assert.Empty(await manager.MyScorecardFeedbackAsync([ids.Appraisal], default));
        var releasedOverview = await employee.MyScorecardOverviewAsync(Today, default);
        Assert.Equal("RELEASED", releasedOverview.Next?.State);
        Assert.Empty(releasedOverview.UpcomingDeadlines);
        Assert.Equal(80m,await db.Set<AppraisalScore>().Where(x=>x.AppraisalId==ids.Appraisal).SumAsync(x=>x.WeightedScore));
        var ack=await KpiEdit(db,ids.Appraisal);ack.Comments="Read; disagreement does not alter scores";await employee.ExecuteAsync("my-appraisal","acknowledge",ack);
        var done=await db.Set<Appraisal>().AsNoTracking().SingleAsync(x=>x.Id==ids.Appraisal);Assert.Equal("ACKNOWLEDGED",done.WorkflowState);Assert.NotNull(done.AcknowledgedAt);
        var snapshots=await db.Set<AppraisalReviewVersion>().Where(x=>x.AppraisalId==ids.Appraisal).ToListAsync();Assert.Equal(new[]{s.EmployeeUser,s.ManagerUser,s.HrUser,s.HrUser,s.EmployeeUser},snapshots.OrderBy(x=>x.Id).Select(x=>x.CreatedBy));
        Assert.True(await db.AuditLogs.AnyAsync(a=>a.EntityType=="Appraisal"&&a.CompanyId==s.Company&&a.UserId==s.HrUser));Assert.True(await db.NotificationEvents.AnyAsync(e=>e.EntityType==nameof(Appraisal)&&e.EntityId==ids.Appraisal));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.appraisal_review_versions SET payload_json=N'{{}}' WHERE appraisal_id={ids.Appraisal}"));
        var completedCycle=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);
        await hr.ExecuteAsync("appraisal-cycles","close-cycle",new(){Id=ids.Cycle,Version=Convert.ToBase64String(completedCycle.RowVersion),Reason="Cycle finished"});
        completedCycle=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);
        await hr.ExecuteAsync("appraisal-cycles","reopen-cycle",new(){Id=ids.Cycle,Version=Convert.ToBase64String(completedCycle.RowVersion),Reason="Authorized result reconsideration"});
        await hr.ExecuteAsync("staff-scorecard","reopen",await KpiEdit(db,ids.Appraisal));
        var reopened=await employee.DetailAsync("my-appraisal",ids.Appraisal);Assert.Equal(2,reopened.Revision);Assert.Null(reopened.ReleasedScore);Assert.Null(reopened.AcknowledgedAt);Assert.Contains(reopened.ReleasedVersions,v=>v.Kind=="ACKNOWLEDGEMENT"&&v.Revision==1);Assert.Contains(reopened.ReleasedVersions,v=>v.Kind=="FINAL"&&v.Revision==1);
        await employee.ExecuteAsync("my-appraisal","submit-self",await KpiEdit(db,ids.Appraisal));
        await manager.ExecuteAsync("team-appraisals","return-self",await KpiEdit(db,ids.Appraisal));
        await employee.ExecuteAsync("my-appraisal","submit-self",await KpiEdit(db,ids.Appraisal));
        await manager.ExecuteAsync("team-appraisals","submit-manager",await KpiEdit(db,ids.Appraisal));
        await hr.ExecuteAsync("staff-scorecard","return-manager",await KpiEdit(db,ids.Appraisal));
        await manager.ExecuteAsync("team-appraisals","submit-manager",await KpiEdit(db,ids.Appraisal));
        await hr.ExecuteAsync("staff-scorecard","finalize",await KpiEdit(db,ids.Appraisal));
        completedCycle=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);
        await hr.ExecuteAsync("appraisal-cycles","close-cycle",new(){Id=ids.Cycle,Version=Convert.ToBase64String(completedCycle.RowVersion),Reason="Finalized, acknowledgement remains available"});
        await hr.ExecuteAsync("staff-scorecard", "release-result", await KpiEdit(db, ids.Appraisal));
        await employee.ExecuteAsync("my-appraisal","acknowledge",await KpiEdit(db,ids.Appraisal));
        Assert.Equal(2,await db.Set<AppraisalReviewVersion>().CountAsync(v=>v.AppraisalId==ids.Appraisal&&v.Kind=="FINAL"));

    }
    [Fact]
    public async Task Kpi_permissions_isolation_eligibility_revocation_and_concurrency_are_enforced()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var employee=KpiService(db,s.EmployeeUser,s.Company,out var http);
        await Assert.ThrowsAsync<KeyNotFoundException>(()=>employee.DetailAsync("my-appraisal",ids.Appraisal+100000));
        var hr=KpiService(db,s.HrUser,s.Company,out _);var forbidden=await KpiEdit(db,ids.Appraisal);await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>employee.ExecuteAsync("my-appraisal","finalize",forbidden));
        var actor=await employee.AccessAsync("my-appraisal");var module=actor.Access.ModuleId;
        await db.RoleModulePermissions.Where(p=>p.CompanyId==s.Company&&p.RoleId==s.Role&&p.ModuleId==module).ExecuteUpdateAsync(set=>set.SetProperty(x=>x.CanView,false));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>employee.DetailAsync("my-appraisal",ids.Appraisal));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>KpiService(db,s.EmployeeUser,s.OtherCompany,out _).AccessAsync("my-appraisal"));
        var disabled=KpiService(db,s.HrUser,s.Company,out _,false);await Assert.ThrowsAsync<AppraisalRuleException>(()=>disabled.ExecuteAsync("appraisal-cycles","save-cycle",new()));
        var c=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("appraisal-cycles","assign",new(){CycleId=ids.Cycle,Version=Convert.ToBase64String(c.RowVersion),EmployeeId=s.Employee,ReviewerId=s.Employee}));
        var stale=await KpiEdit(db,ids.Appraisal);stale.Version=Convert.ToBase64String(new byte[8]);stale.ReviewerId=s.Hr;
        await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("staff-scorecard","reassign",stale));
        Assert.True(await db.AuditLogs.AnyAsync(a=>a.EntityType=="AppraisalAccessDenied"&&a.CompanyId==s.Company));
    }
    [Fact]
    public async Task Kpi_migration_is_gated_repeatable_and_does_not_regrant_or_change_legacy_data()
    {
        await KpiSchema();await using var db=fixture.NewContext();await db.Database.OpenConnectionAsync();
        var script=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/143_KpiAppraisalWorkflow.sql"));
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveKpiAppraisal',@value=0;");
        Assert.Equal(56300,(await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(script))).Number);
        var grants=await db.RoleModulePermissions.CountAsync();var allowed=await db.RoleModuleActionPermissions.CountAsync();var reviews=await db.Set<Appraisal>().CountAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveKpiAppraisal',@value=1;");await db.Database.ExecuteSqlRawAsync(script);await db.Database.ExecuteSqlRawAsync(script);
        Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());Assert.Equal(allowed,await db.RoleModuleActionPermissions.CountAsync());Assert.Equal(reviews,await db.Set<Appraisal>().CountAsync());
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/144_VerifyKpiAppraisalWorkflow.sql")));
    }
}
