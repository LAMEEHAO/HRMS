using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    private async Task<(long Template,long Cycle,long Appraisal)> KpiAgreed(KpiScenario s)
    {
        var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var employee=KpiService(db,s.EmployeeUser,s.Company,out _);var edit=await KpiEdit(db,ids.Appraisal);
        edit.Name="Synthetic agreed goal";edit.Target=10;edit.Weight=100;edit.Direction="HIGHER";edit.DueDate=Today.AddDays(20);edit.SectionId=(await db.Set<AppraisalFormSection>().SingleAsync(x=>x.FormVersionId==ids.Template&&x.Kind=="KPI")).Id;
        await employee.ExecuteAsync("my-scorecard","save-goal",edit);await employee.ExecuteAsync("my-scorecard","submit-goals",await KpiEdit(db,ids.Appraisal));
        var manager=KpiService(db,s.ManagerUser,s.Company,out _);await manager.ExecuteAsync("team-appraisals","agree-goals",await KpiEdit(db,ids.Appraisal));return ids;
    }
    [Fact]
    public async Task Kpi_goal_returns_reassignment_and_revision_keep_old_agreements_and_lock_submissions()
    {
        var s=await KpiSeed();var ids=await KpiAgreed(s);await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);var employee=KpiService(db,s.EmployeeUser,s.Company,out _);
        var current=await KpiEdit(db,ids.Appraisal);var a=await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);var oldAgreement=a.GoalAgreementId;
        var oldGoal=await db.Set<AppraisalGoalVersion>().AsNoTracking().SingleAsync(v=>v.AgreementId==oldAgreement);
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.appraisal_goal_versions SET title=N'Not allowed' WHERE id={oldGoal.Id}"));
        await hr.ExecuteAsync("staff-scorecard","change-goals",current);var revised=await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);Assert.Equal(2,revised.ReviewRevision);Assert.NotEqual(oldAgreement,revised.GoalAgreementId);
        Assert.Equal("AGREED",(await db.Set<AppraisalGoalAgreement>().AsNoTracking().SingleAsync(g=>g.Id==oldAgreement)).State);Assert.Equal("Synthetic agreed goal",(await db.Set<AppraisalGoalVersion>().AsNoTracking().SingleAsync(v=>v.Id==oldGoal.Id)).Title);
        await employee.ExecuteAsync("my-appraisal","submit-goals",await KpiEdit(db,ids.Appraisal));var manager=KpiService(db,s.ManagerUser,s.Company,out _);await manager.ExecuteAsync("team-appraisals","return-goals",await KpiEdit(db,ids.Appraisal));
        Assert.Equal("GOAL_DRAFT",(await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal)).WorkflowState);
        var reassignment=await KpiEdit(db,ids.Appraisal);reassignment.ReviewerId=s.Hr;await hr.ExecuteAsync("staff-scorecard","reassign",reassignment);
        var changed=await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal);Assert.Equal(s.Hr,changed.SupervisorId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>manager.DetailAsync("team-appraisals",ids.Appraisal));
        var noReason=await KpiEdit(db,ids.Appraisal);noReason.Reason="";await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("staff-scorecard","change-goals",noReason));
    }
    [Fact]
    public async Task Kpi_published_template_versions_and_scoring_configuration_are_immutable()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);
        var template=await db.Set<AppraisalFormVersion>().AsNoTracking().SingleAsync(v=>v.Id==ids.Template);
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.appraisal_form_versions SET scoring_policy_json=N'{{}}' WHERE id={template.Id}"));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.appraisal_form_criteria SET weight_percentage=1 WHERE form_version_id={template.Id}"));
        var revision=await hr.ExecuteAsync("appraisal-cycles","revise-template",new(){Id=template.Id,Version=Convert.ToBase64String(template.RowVersion)});
        Assert.NotEqual(ids.Template,revision);Assert.False((await db.Set<AppraisalFormVersion>().AsNoTracking().SingleAsync(v=>v.Id==revision)).IsImmutable);
        Assert.Equal(ids.Template,(await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal)).FormVersionId);
        var c=await db.Set<AppraisalCycle>().AsNoTracking().SingleAsync(c=>c.Id==ids.Cycle);await Assert.ThrowsAsync<AppraisalRuleException>(()=>hr.ExecuteAsync("appraisal-cycles","close-cycle",new(){Id=c.Id,Version=Convert.ToBase64String(c.RowVersion),Reason="Cannot close incomplete reviews"}));
    }
    [Fact]
    public async Task Kpi_success_and_audit_and_outbox_share_one_transaction()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var employee=KpiService(db,s.EmployeeUser,s.Company,out _);
        var edit=await KpiEdit(db,ids.Appraisal);edit.Name="Atomic goal";edit.Target=10;edit.Weight=100;edit.Direction="HIGHER";edit.DueDate=Today.AddDays(20);edit.SectionId=(await db.Set<AppraisalFormSection>().SingleAsync(x=>x.FormVersionId==ids.Template&&x.Kind=="KPI")).Id;
        await employee.ExecuteAsync("my-scorecard","save-goal",edit);var events=await db.NotificationEvents.CountAsync(e=>e.EntityType==nameof(Appraisal)&&e.EntityId==ids.Appraisal);var history=await db.Set<AppraisalStatusHistory>().CountAsync(h=>h.AppraisalId==ids.Appraisal);
#pragma warning disable EF1002 // Generated bigint from this synthetic fixture only; DDL cannot bind constraint parameters.
        await db.Database.ExecuteSqlRawAsync($"ALTER TABLE dbo.audit_logs WITH NOCHECK ADD CONSTRAINT CK_kpi_test_audit_failure CHECK(entity_type<>N'Appraisal' OR entity_id<>{ids.Appraisal});");
#pragma warning restore EF1002
        try
        {
            await Assert.ThrowsAsync<DbUpdateException>(()=>employee.ExecuteAsync("my-scorecard","submit-goals",KpiEdit(db,ids.Appraisal).GetAwaiter().GetResult()));
            Assert.Equal("GOAL_DRAFT",(await db.Set<Appraisal>().AsNoTracking().SingleAsync(a=>a.Id==ids.Appraisal)).WorkflowState);
            Assert.Equal(history,await db.Set<AppraisalStatusHistory>().CountAsync(h=>h.AppraisalId==ids.Appraisal));Assert.Equal(events,await db.NotificationEvents.CountAsync(e=>e.EntityType==nameof(Appraisal)&&e.EntityId==ids.Appraisal));
        }
        finally{await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.audit_logs DROP CONSTRAINT CK_kpi_test_audit_failure;");}
    }
    [Fact]
    public async Task Kpi_company_objective_versions_are_explicit_and_parent_versions_stay_pinned()
    {
        var s=await KpiSeed();var ids=await KpiAssign(s);await using var db=fixture.NewScopedContext(s.Company);var hr=KpiService(db,s.HrUser,s.Company,out _);
        var id=await hr.ExecuteAsync("corporate-kpi","save-objective",new(){CycleId=ids.Cycle,EmployeeId=s.Hr,Name="Synthetic company objective",Direction="HIGHER",Target=100,Weight=100,DueDate=Today.AddDays(20)});
        var goal=await db.Set<AppraisalGoal>().AsNoTracking().SingleAsync(g=>g.Id==id);var v1=goal.CurrentVersionId;
        await hr.ExecuteAsync("corporate-kpi","publish-objective",new(){Id=id,Version=Convert.ToBase64String(goal.RowVersion),CycleId=ids.Cycle,EmployeeId=s.Hr,Reason="Publish synthetic company objective"});
        goal=await db.Set<AppraisalGoal>().AsNoTracking().SingleAsync(g=>g.Id==id);
        await hr.ExecuteAsync("corporate-kpi","save-objective",new(){Id=id,Version=Convert.ToBase64String(goal.RowVersion),CycleId=ids.Cycle,EmployeeId=s.Hr,Name="Changed objective draft",Direction="HIGHER",Target=200,Weight=100,DueDate=Today.AddDays(20)});
        var parents=await hr.ObjectivesAsync("corporate-kpi",ids.Cycle,allPublished:true);Assert.Contains(parents,p=>p.Goal.Id==id&&p.Version.Id==v1&&p.Version.Target==100);
        Assert.Equal(2,await db.Set<AppraisalGoalVersion>().CountAsync(v=>v.GoalId==id));Assert.Equal(v1,(await db.Set<AppraisalGoal>().AsNoTracking().SingleAsync(g=>g.Id==id)).PublishedVersionId);
    }
}
