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
    public async Task Rating_only_appraisal_requires_a_written_goal_before_submission()
    {
        var scenario = await KpiSeed();
        var template = KpiTemplate();
        template.Sections = template.Sections.Where(section => section.Kind == "RATING").ToList();
        template.Sections.Single().Weight = 100;
        var ids = await KpiAssign(scenario, template);
        await using var db = fixture.NewScopedContext(scenario.Company);
        var employee = KpiService(db, scenario.EmployeeUser, scenario.Company, out _);

        await Assert.ThrowsAsync<AppraisalRuleException>(async () =>
            await employee.ExecuteAsync("my-appraisal", "submit-goals", await KpiEdit(db, ids.Appraisal)));

        var draft = await KpiEdit(db, ids.Appraisal);
        draft.Name = "Improve the team handover";
        draft.Description = "Write a checklist for recurring tasks.";
        await employee.ExecuteAsync("my-appraisal", "save-goal", draft);
        await employee.ExecuteAsync("my-appraisal", "submit-goals", await KpiEdit(db, ids.Appraisal));

        var manager = KpiService(db, scenario.ManagerUser, scenario.Company, out _);
        var review = await manager.DetailAsync("team-appraisals", ids.Appraisal);
        Assert.Equal("GOALS_PENDING", review.State);
        var goal = Assert.Single(review.Goals);
        Assert.Equal(draft.Name, goal.Title);
        Assert.Equal(draft.Description, goal.Description);
        Assert.Null(goal.SectionId);
    }

    [Fact]
    public async Task Kpi_due_today_status_matches_cycle_summary_for_missing_and_below_target_results()
    {
        var scenario = await KpiSeed(); var ids = await KpiAssign(scenario);
        await using var db = fixture.NewScopedContext(scenario.Company);
        var service = KpiService(db, scenario.HrUser, scenario.Company, out _);
        var id = await service.ExecuteAsync("corporate-kpi", "save-objective", new() { CycleId = ids.Cycle, EmployeeId = scenario.Hr, Name = "Due today", Target = 100, Weight = 100, DueDate = Today });
        var row = await service.ObjectiveDetailAsync("corporate-kpi", id, default);
        await service.ExecuteAsync("corporate-kpi", "publish-objective", new() { Id = id, CycleId = ids.Cycle, Version = Convert.ToBase64String(row.Goal.RowVersion), Reason = "Publish due-today KPI" });
        foreach (decimal? actual in new decimal?[] { null, 80, 100 })
        {
            row = await service.ObjectiveDetailAsync("corporate-kpi", id, default);
            await service.ExecuteAsync("corporate-kpi", "objective-progress", new() { Id = id, CycleId = ids.Cycle, Version = Convert.ToBase64String(row.Goal.RowVersion), Actual = actual });
            row = await service.ObjectiveDetailAsync("corporate-kpi", id, default);
            var summary = Assert.Single((await service.CorporateSummaryAsync(ids.Cycle, Today, default)).Rows);
            Assert.Equal(actual is not 100, summary.Overdue);
            Assert.Equal(summary.Overdue, HrmsLogin.Pages.Dashboard.CorporateKpiDisplay.Status(row, Today).Code == "overdue");
        }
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
        var (processor, mail) = AppraisalMail(db, s.EmployeeUser, s.Company);
        await DeliverAppraisalMail(db, processor);
        await AssertAppraisalEmail(db, mail, s.EmployeeUser, "Appraisal returned for changes", "appraisal/my-appraisal");
        await employee.ExecuteAsync("my-appraisal", "submit-goals", await KpiEdit(db, ids.Appraisal));
        await DeliverAppraisalMail(db, processor);
        var reassignment=await KpiEdit(db,ids.Appraisal);reassignment.ReviewerId=s.Hr;await hr.ExecuteAsync("staff-scorecard","reassign",reassignment);
        await DeliverAppraisalMail(db, processor);
        await AssertAppraisalEmail(db, mail, s.HrUser, "Appraisal assignment updated", "appraisal/team-appraisals");
        await AssertAppraisalEmail(db, mail, s.ManagerUser, "Appraisal assignment removed", "appraisal/team-appraisals");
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
        var id=await hr.ExecuteAsync("corporate-kpi","save-objective",new(){CycleId=ids.Cycle,EmployeeId=s.Employee,Name="Synthetic company objective",Direction="HIGHER",Target=100,Weight=100,DueDate=Today.AddDays(20)});
        var goal=await db.Set<AppraisalGoal>().AsNoTracking().SingleAsync(g=>g.Id==id);var v1=goal.CurrentVersionId;
        await hr.ExecuteAsync("corporate-kpi","publish-objective",new(){Id=id,Version=Convert.ToBase64String(goal.RowVersion),CycleId=ids.Cycle,EmployeeId=s.Hr,Reason="Publish synthetic company objective"});
        goal = await db.Set<AppraisalGoal>().AsNoTracking().SingleAsync(g => g.Id == id);
        await db.Employees.Where(e => e.Id == s.Employee).ExecuteUpdateAsync(update => update.SetProperty(e => e.IsActive, false));
        await hr.ExecuteAsync("corporate-kpi", "objective-progress", new()
        {
            Id = id, Version = Convert.ToBase64String(goal.RowVersion), CycleId = ids.Cycle, Actual = 80
        });
        goal=await db.Set<AppraisalGoal>().AsNoTracking().SingleAsync(g=>g.Id==id);
        await hr.ExecuteAsync("corporate-kpi","save-objective",new(){Id=id,Version=Convert.ToBase64String(goal.RowVersion),CycleId=ids.Cycle,EmployeeId=s.Manager,Name="Changed objective draft",Direction="LOWER",Target=200,Weight=100,DueDate=Today.AddDays(20)});
        var parents=await hr.ObjectivesAsync("corporate-kpi",ids.Cycle,allPublished:true);Assert.Contains(parents,p=>p.Goal.Id==id&&p.Version.Id==v1&&p.Version.Target==100);
        Assert.Equal(2, await db.Set<AppraisalGoalVersion>().CountAsync(v => v.GoalId == id));
        var detail = await hr.ObjectiveDetailAsync("corporate-kpi", id, default);
        Assert.Equal(s.Manager, detail.Goal.OwnerEmployeeId);
        Assert.Equal(v1, detail.Goal.PublishedVersionId);
        Assert.Equal(80m, detail.Goal.ProgressActual);
        await hr.ExecuteAsync("corporate-kpi", "publish-objective", new()
        {
            Id = id, Version = Convert.ToBase64String(detail.Goal.RowVersion), CycleId = ids.Cycle,
            Reason = "Publish revised measurement"
        });
        var published = await hr.ObjectiveDetailAsync("corporate-kpi", id, default);
        Assert.Null(published.Goal.ProgressActual);
        Assert.Equal("LOWER", published.PublishedDefinition!.Direction);
    }

    [Fact]
    public async Task Kpi_rate_rollup_scores_the_cycle_and_preserves_history_on_archive()
    {
        var scenario = await KpiSeed();
        var setup = await KpiAssign(scenario);
        await using var db = fixture.NewScopedContext(scenario.Company);
        var service = KpiService(db, scenario.HrUser, scenario.Company, out _);

        async Task<AppraisalObjectiveRow> Publish(string slug, AppraisalEdit edit)
        {
            var id = await service.ExecuteAsync(slug, "save-objective", edit);
            var draft = await service.ObjectiveDetailAsync(slug, id, default);
            edit.Id = id;
            edit.Version = Convert.ToBase64String(draft.Goal.RowVersion);
            edit.Reason = "Approved test definition";
            await service.ExecuteAsync(slug, "publish-objective", edit);
            return await service.ObjectiveDetailAsync(slug, id, default);
        }

        var company = await Publish("corporate-kpi", new()
        {
            CycleId = setup.Cycle, EmployeeId = scenario.Hr, Name = "Response rate", RollupMode = "RATE",
            Unit = "%", Weight = 100, Target = 100, DueDate = Today.AddDays(20)
        });
        for (var number = 1; number <= 2; number++)
        {
            var site = new BranchSite { CompanyId = scenario.Company, SiteCode = $"SITE{number}", SiteName = $"Site {number}", IsActive = true };
            db.Add(site);
            await db.SaveChangesAsync();
            var row = await Publish("site-operational-kpi", new()
            {
                CycleId = setup.Cycle, EmployeeId = scenario.Hr, BranchId = site.Id, ParentVersionId = company.Version.Id,
                Name = $"Response rate at Site {number}", Unit = "%", Weight = 100, Target = 100, DueDate = Today.AddDays(20)
            });
            Assert.Null((await service.CorporateSummaryAsync(setup.Cycle, Today, default)).Score);
            await service.ExecuteAsync("site-operational-kpi", "objective-progress", new()
            {
                Id = row.Goal.Id, Version = Convert.ToBase64String(row.Goal.RowVersion), CycleId = setup.Cycle,
                EmployeeId = scenario.Hr, BranchId = site.Id,
                Numerator = number == 1 ? 90 : 380, Denominator = number == 1 ? 100 : 400
            });
        }

        var current = await service.ObjectiveDetailAsync("corporate-kpi", company.Goal.Id, default);
        Assert.Equal(94m, current.Goal.ProgressActual);
        Assert.Equal(94m, (await service.CorporateSummaryAsync(setup.Cycle, Today, default)).Score);
        var sum = await Publish("corporate-kpi", new()
        {
            CycleId = setup.Cycle, EmployeeId = scenario.Hr, Name = "Completed jobs", RollupMode = "SUM",
            Unit = "jobs", Weight = 40, Target = 100, DueDate = Today.AddDays(20)
        });
        Assert.Null((await service.CorporateSummaryAsync(setup.Cycle, Today, default)).Score);
        var branchId = await db.BranchSites.Where(site => site.CompanyId == scenario.Company && site.SiteCode == "SITE1")
            .Select(site => site.Id).SingleAsync();
        var sumSite = await Publish("site-operational-kpi", new()
        {
            CycleId = setup.Cycle, EmployeeId = scenario.Hr, BranchId = branchId, ParentVersionId = sum.Version.Id,
            Name = "Completed jobs at Site 1", Unit = "jobs", Weight = 100, Target = 100, DueDate = Today.AddDays(20)
        });
        await service.ExecuteAsync("site-operational-kpi", "objective-progress", new()
        {
            Id = sumSite.Goal.Id, Version = Convert.ToBase64String(sumSite.Goal.RowVersion), CycleId = setup.Cycle,
            EmployeeId = scenario.Hr, BranchId = branchId, Actual = 80
        });
        Assert.Equal(80m, (await service.ObjectiveDetailAsync("corporate-kpi", sum.Goal.Id, default)).Goal.ProgressActual);
        var revised = await service.ExecuteAsync("corporate-kpi", "save-objective", new()
        {
            Id = current.Goal.Id, Version = Convert.ToBase64String(current.Goal.RowVersion),
            CycleId = setup.Cycle, EmployeeId = scenario.Hr, Name = "Response rate", RollupMode = "RATE",
            Unit = "%", Weight = 60, Target = 100, DueDate = Today.AddDays(20)
        });
        current = await service.ObjectiveDetailAsync("corporate-kpi", revised, default);
        await service.ExecuteAsync("corporate-kpi", "publish-objective", new()
        {
            Id = revised, Version = Convert.ToBase64String(current.Goal.RowVersion), CycleId = setup.Cycle,
            Reason = "Rebalance test weights"
        });
        Assert.Equal(88.4m, (await service.CorporateSummaryAsync(setup.Cycle, Today, default)).Score);
        current = await service.ObjectiveDetailAsync("corporate-kpi", revised, default);
        await service.ExecuteAsync("corporate-kpi", "archive-objective", new()
        {
            Id = current.Goal.Id, Version = Convert.ToBase64String(current.Goal.RowVersion), CycleId = setup.Cycle,
            Reason = "Retire synthetic KPI"
        });
        var remaining = await service.CorporateSummaryAsync(setup.Cycle, Today, default);
        Assert.Equal(sum.Goal.Id, Assert.Single(remaining.Rows).Id);
        Assert.Null(remaining.Score);
        Assert.Single((await service.ObjectiveRegisterAsync("corporate-kpi", setup.Cycle, null, 1, archived: true)).Rows);
        var history = await service.CorporateMeasurementsAsync([company.Goal.Id], default);
        Assert.Contains(history[company.Goal.Id], reading => reading.Actual == 94m);
    }

}
