using HrmsLogin.Services.Localization;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class AppraisalService
{
    private static void Setup(AppraisalActor a, string right, string action)
    { if (a.Access.RouteSlug != "appraisal-cycles") throw new UnauthorizedAccessException(); AppraisalAuthorization.Operation(a, right, action); }
    internal Task<IReadOnlyDictionary<long, string>> CycleManagerChoicesAsync(AppraisalActor actor, CancellationToken ct)
        => authorization.CycleManagerChoicesAsync(actor, ct);

    private async Task<long> SaveCycle(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        Setup(actor, i.Id == 0 ? "create" : "edit", "cycle.manage");
        if (i.PeriodStart == default || i.PeriodStart > i.PeriodEnd || i.GoalsDue < i.PeriodStart || i.GoalsDue > i.SelfDue || i.SelfDue > i.ManagerDue || i.ManagerDue > i.FinalizationDue || i.FinalizationDue < i.PeriodEnd)
            throw new AppraisalRuleException(Loc.T("Check the review period and stage deadlines: goals, self-assessment, manager review, then finalization; finalization cannot precede the period end."));
        var version = await Template(i.TemplateVersionId, actor, ct);
        var existing = i.Id == 0 ? null : await Cycle(i.Id, actor, ct);
        if (!version.IsImmutable || (version.IsRetired && existing?.TemplateVersionId != version.Id) || version.ScoringVersion != 2) throw new AppraisalRuleException(Loc.T("Select a published, current version-2 template."));
        AppraisalCycle cycle;
        if (i.Id == 0)
        {
            cycle = new() { CompanyId = actor.CompanyId, WorkflowVersion = 2, WorkflowState = "DRAFT", StatusId = await Status("DRAFT", ct) };
            db.Add(cycle); Stamp(cycle, actor, true);
        }
        else
        {
            cycle = existing!; CheckVersion(cycle.RowVersion, i.Version);
            if (cycle.WorkflowVersion != 2 || cycle.WorkflowState == "CLOSED") throw new AppraisalRuleException(Loc.T("Closed and historical cycles are read-only."));
            if (cycle.WorkflowState == "OPEN") _ = Required(i.Reason, Loc.T("a reason for changing open-cycle deadlines"));
            if (cycle.TemplateVersionId != i.TemplateVersionId && await db.Set<Appraisal>().AnyAsync(a => a.AppraisalCycleId == cycle.Id, ct))
                throw new AppraisalRuleException(Loc.T("A cycle's template cannot change after participants have been assigned."));
            Stamp(cycle, actor);
        }
        var previousManagers = cycle.CycleManagerIds;
        if (i.SetCycleManagers)
        {
            if (cycle.CreatedBy != actor.UserId) throw new UnauthorizedAccessException();
            var managers = i.CycleManagerIds.Distinct().Order().ToArray();
            var eligible = await CycleManagerChoicesAsync(actor, ct);
            if (managers.Length is < 1 or > 25 || managers.Any(id => !eligible.ContainsKey(id)))
                throw new AppraisalRuleException(Loc.T("Select between 1 and 25 authorized cycle managers."));
            cycle.CycleManagersJson = System.Text.Json.JsonSerializer.Serialize(managers);
        }
        else if (i.Id == 0)
        {
            cycle.CycleManagersJson = "[]";
        }
        var before = new { cycle.CycleCode, cycle.TemplateVersionId, cycle.CycleName, cycle.PeriodStart, cycle.PeriodEnd, cycle.GoalsDue, cycle.SelfDue, cycle.ManagerDue, cycle.FinalizationDue, CycleManagerIds = previousManagers };
        cycle.CycleCode = Required(i.Code, Loc.T("a cycle code"), 100); cycle.CycleName = Required(i.Name, Loc.T("a cycle name"), 200);
        cycle.PeriodStart = i.PeriodStart; cycle.PeriodEnd = i.PeriodEnd; cycle.GoalsDue = i.GoalsDue; cycle.SelfDue = i.SelfDue; cycle.ManagerDue = i.ManagerDue; cycle.FinalizationDue = i.FinalizationDue; cycle.TemplateVersionId = version.Id;
        await RefreshCycleNotificationDeadlines(cycle, ct);
        await db.SaveChangesAsync(ct); Audit("AppraisalCycle", cycle.Id, i.Id == 0 ? "Create cycle" : "Update cycle", actor, before, new { cycle.CycleCode, cycle.TemplateVersionId, cycle.CycleName, cycle.PeriodStart, cycle.PeriodEnd, cycle.GoalsDue, cycle.SelfDue, cycle.ManagerDue, cycle.FinalizationDue, cycle.CycleManagerIds, reason = i.Reason }); return cycle.Id;
    }
    private async Task RefreshCycleNotificationDeadlines(AppraisalCycle cycle, CancellationToken ct)
    {
        if(cycle.Id==0)return;
        var states=await Reviews(cycle.CompanyId).Where(a=>a.AppraisalCycleId==cycle.Id).Select(a=>new{a.Id,a.WorkflowState}).ToDictionaryAsync(a=>a.Id,a=>a.WorkflowState,ct);
        var ids=states.Keys.ToArray();
        var tasks=await db.NotificationRecipients.Where(n=>n.CompanyId==cycle.CompanyId&&n.EntityType==nameof(Appraisal)&&ids.Contains(n.EntityId)&&n.RequiresAction&&n.ResolvedAt==null).ToListAsync(ct);
        var zone=await time.GetTimeZoneAsync(ct);
        foreach(var task in tasks){
            DateOnly? due=states[task.EntityId] switch {"GOAL_DRAFT" or "GOALS_PENDING"=>cycle.GoalsDue,"SELF_ASSESSMENT"=>cycle.SelfDue,"MANAGER_REVIEW"=>cycle.ManagerDue,"HR_REVIEW"=>cycle.FinalizationDue,_=>null};
            if(due is null)continue;
            var deadline=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(due.Value.ToDateTime(new TimeOnly(23,59,59),DateTimeKind.Unspecified),zone));
            if(task.DueAt!=deadline){task.DueAt=deadline;task.ReminderCount=0;task.LastReminderAt=null;}
        }
    }
    private async Task<long> CycleTransition(AppraisalActor actor, string op, AppraisalEdit i, CancellationToken ct)
    {
        Setup(actor, "edit", op == "close-cycle" ? "cycle.close" : "cycle.open"); var c = await Cycle(i.Id, actor, ct); CheckVersion(c.RowVersion, i.Version);
        if (c.WorkflowVersion != 2) throw new AppraisalRuleException(Loc.T("Historical cycles are read-only."));
        if (op != "close-cycle" && !c.CanOpenAs(actor.UserId)) throw new UnauthorizedAccessException();
        var reason = Required(i.Reason, Loc.T("a reason")); var before = c.WorkflowState;
        if (op == "reopen-cycle")
        {
            if (c.WorkflowState != "CLOSED") throw new AppraisalRuleException(Loc.T("Only a closed workflow cycle can be reopened."));
            c.WorkflowState = "OPEN";
        }
        else if (op == "open-cycle")
        {
            if (c.WorkflowState != "DRAFT") throw new AppraisalRuleException(Loc.T("Only a draft cycle can be opened."));
            var template = await Template(c.TemplateVersionId ?? 0, actor, ct);
            if (!template.IsImmutable || template.IsRetired || template.ScoringVersion != 2) throw new AppraisalRuleException(Loc.T("Publish the selected template before opening this cycle."));
            var participants = await Reviews(actor.CompanyId).Where(a => a.AppraisalCycleId == c.Id && a.WorkflowVersion == 2).ToListAsync(ct);
            c.WorkflowState = "OPEN";
            foreach (var appraisal in participants) db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(Appraisal), EntityId = appraisal.Id, State = $"{appraisal.ReviewRevision}:{appraisal.WorkflowState}", CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow });
        }
        else
        {
            if (c.WorkflowState != "OPEN") throw new AppraisalRuleException(Loc.T("Only an open cycle can be closed."));
            if (await Reviews(actor.CompanyId).AnyAsync(a => a.AppraisalCycleId == c.Id && a.WorkflowState != "FINALIZED" && a.WorkflowState != "RELEASED" && a.WorkflowState != "ACKNOWLEDGED" && a.WorkflowState != "CANCELLED", ct))
                throw new AppraisalRuleException(Loc.T("Finish or explicitly cancel every unfinished appraisal before closing the cycle."));
            c.WorkflowState = "CLOSED";
        }
        c.StatusId = await Status(c.WorkflowState, ct); Stamp(c, actor); Audit("AppraisalCycle", c.Id, op, actor, new { state = before }, new { state = c.WorkflowState, reason }); return c.Id;
    }
    private async Task<AppraisalFormVersion> Template(long id, AppraisalActor actor, CancellationToken ct) =>
        await db.Set<AppraisalFormVersion>().SingleOrDefaultAsync(v => v.Id == id && v.DeletedAt == null && db.Set<AppraisalForm>().Any(f => f.Id == v.AppraisalFormId && f.CompanyId == actor.CompanyId && f.DeletedAt == null && f.IsActive), ct) ?? throw new KeyNotFoundException();
    private static void ValidateSections(IReadOnlyList<AppraisalSectionDraft> sections)
    {
        if (sections.Count is < 1 or > 10 || sections.Sum(s => s.Weight) != 100 || sections.Any(s => s.Weight <= 0 || s.Weight > 100 || decimal.Round(s.Weight, 2) != s.Weight)) throw new AppraisalRuleException(Loc.T("Add 1–10 sections with positive weights totaling 100%."));
        foreach (var s in sections)
        {
            _ = Required(s.Name, Loc.T("a section name"), 200);
            if (s.Kind is not ("KPI" or "RATING")) throw new AppraisalRuleException(Loc.T("Select a KPI or rating section."));
            if (s.Kind == "KPI") continue;
            if (s.Criteria.Count is < 1 or > 30 || s.Criteria.Sum(c => c.Weight) != 100 || s.Criteria.Any(c => c.Weight <= 0 || c.Weight > 100 || c.Minimum < 0 || c.Maximum <= c.Minimum || c.Maximum > 100 || decimal.Round(c.Weight, 2) != c.Weight || decimal.Round(c.Minimum, 2) != c.Minimum || decimal.Round(c.Maximum, 2) != c.Maximum))
                throw new AppraisalRuleException(Loc.T("Each rating section needs 1–30 criteria, weights totaling 100%, and valid 0–100 rating ranges."));
            foreach (var c in s.Criteria)
            {
                _ = Required(c.Name, Loc.T("a criterion name"), 200); _ = Required(c.Guidance, Loc.T("rating guidance"), 2000);
                if (c.Description?.Length > 1000) throw new AppraisalRuleException(Loc.T("Criterion descriptions must be no longer than 1,000 characters."));
            }
        }
    }
    private async Task<long> SaveTemplate(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        Setup(actor, i.Id == 0 ? "create" : "edit", "template.manage"); ValidateSections(i.Sections);
        var name = Required(i.Name, Loc.T("a template version name"), 200); AppraisalFormVersion v;
        if (i.Id == 0)
        {
            var code = Required(i.Code, Loc.T("a template code"), 100);
            var form = await db.Set<AppraisalForm>().SingleOrDefaultAsync(f => f.CompanyId == actor.CompanyId && f.FormCode == code && f.DeletedAt == null, ct);
            if (form == null) { form = new() { CompanyId = actor.CompanyId, FormCode = code, FormName = name }; db.Add(form); Stamp(form, actor, true); await db.SaveChangesAsync(ct); }
            if (await db.Set<AppraisalFormVersion>().AnyAsync(x => x.AppraisalFormId == form.Id && !x.IsImmutable && x.ScoringVersion == 2 && x.DeletedAt == null, ct))
                throw new AppraisalRuleException(Loc.T("This template already has a draft. Open it to continue editing."));
            var next = (await db.Set<AppraisalFormVersion>().Where(x => x.AppraisalFormId == form.Id).MaxAsync(x => (int?)x.VersionNo, ct) ?? 0) + 1;
            v = new() { AppraisalFormId = form.Id, VersionNo = next, StatusId = await FormStatus("DRAFT", ct), EffectiveFrom = i.PeriodStart == default ? await time.GetTodayAsync(ct) : i.PeriodStart, ScoringVersion = 2, ScoringPolicyJson = AppraisalScoring.Policy };
            db.Add(v); Stamp(v, actor, true); await db.SaveChangesAsync(ct);
        }
        else
        {
            v = await Template(i.Id, actor, ct); CheckVersion(v.RowVersion, i.Version);
            if (v.IsImmutable || v.ScoringVersion != 2) throw new AppraisalRuleException(Loc.T("Create a new version to change a published or historical template."));
            var criteria = await db.Set<AppraisalCriterion>().Where(c => c.FormVersionId == v.Id).ToListAsync(ct); db.RemoveRange(criteria); await db.SaveChangesAsync(ct);
            db.RemoveRange(await db.Set<AppraisalFormSection>().Where(s => s.FormVersionId == v.Id).ToListAsync(ct)); await db.SaveChangesAsync(ct); Stamp(v, actor);
        }
        v.VersionName = name; v.ScoringPolicyJson = AppraisalScoring.Policy;
        await AddSections(v, actor, i.Sections, ct); await db.SaveChangesAsync(ct);
        Audit("AppraisalTemplate", v.Id, i.Id == 0 ? "Create template version" : "Update template draft", actor, after: new { v.AppraisalFormId, v.VersionNo, sectionCount = i.Sections.Count, scoringVersion = 2 }); return v.Id;
    }
    private async Task AddSections(AppraisalFormVersion v, AppraisalActor actor, IReadOnlyList<AppraisalSectionDraft> sections, CancellationToken ct)
    {
        for (var n = 0; n < sections.Count; n++)
        {
            var item = sections[n]; var section = new AppraisalFormSection { FormVersionId = v.Id, Name = item.Name.Trim(), Kind = item.Kind, Weight = item.Weight, DisplayOrder = n }; db.Add(section); Stamp(section, actor, true); await db.SaveChangesAsync(ct);
            var criteria = item.Kind == "KPI" ? new List<AppraisalCriterionDraft> { new() { Name = item.Name, Weight = 100, Minimum = 0, Maximum = 100, Guidance = "Agreed goal achievements, capped at 100; server-calculated." } } : item.Criteria;
            for (var k = 0; k < criteria.Count; k++)
            {
                var c = criteria[k]; var criterion = new AppraisalCriterion
                {
                    FormVersionId = v.Id,
                    SectionId = section.Id,
                    CriterionCode = $"S{n + 1}C{k + 1}",
                    CriterionName = c.Name.Trim(),
                    Description = c.Description,
                    DisplayOrder = k,
                    WeightPercentage = c.Weight,
                    MinScore = c.Minimum,
                    MaxScore = c.Maximum,
                    IsRequired = c.IsRequired,
                    CriterionKind = item.Kind == "KPI" ? "GOAL_AGGREGATE" : "RATING",
                    RatingGuidance = c.Guidance
                }; db.Add(criterion); Stamp(criterion, actor, true);
            }
            await db.SaveChangesAsync(ct);
        }
    }
    private async Task<long> ReviseTemplate(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        Setup(actor, "create", "template.manage"); var old = await Template(i.Id, actor, ct); CheckVersion(old.RowVersion, i.Version);
        if (!old.IsImmutable || old.ScoringVersion != 2) throw new AppraisalRuleException(Loc.T("Clone a published version-2 template. Historical templates require a new explicit scoring configuration."));
        var form = await db.Set<AppraisalForm>().SingleAsync(f => f.Id == old.AppraisalFormId, ct);
        var sections = await db.Set<AppraisalFormSection>().Where(s => s.FormVersionId == old.Id).OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var criteria = await db.Set<AppraisalCriterion>().Where(c => c.FormVersionId == old.Id).OrderBy(c => c.DisplayOrder).ToListAsync(ct);
        var copy = new AppraisalEdit { Code = form.FormCode, Name = old.VersionName + " (revision)", Sections = sections.Select(s => new AppraisalSectionDraft { Name = s.Name, Kind = s.Kind, Weight = s.Weight, Criteria = criteria.Where(c => c.SectionId == s.Id && c.CriterionKind == "RATING").Select(c => new AppraisalCriterionDraft { Name = c.CriterionName, Description = c.Description, Weight = c.WeightPercentage, Minimum = c.MinScore, Maximum = c.MaxScore, IsRequired = c.IsRequired, Guidance = c.RatingGuidance }).ToList() }).ToList() };
        return await SaveTemplate(actor, copy, ct);
    }
    private async Task<long> TemplateTransition(AppraisalActor actor, string op, AppraisalEdit i, CancellationToken ct)
    {
        Setup(actor, "edit", "template.publish"); var v = await Template(i.Id, actor, ct); CheckVersion(v.RowVersion, i.Version);
        if (v.ScoringVersion != 2) throw new AppraisalRuleException(Loc.T("Historical template versions are read-only."));
        var reason = op == "publish-template" && string.IsNullOrWhiteSpace(i.Reason)
            ? "Template published"
            : Required(i.Reason, Loc.T("a publication/retirement reason"));
        if (op == "publish-template")
        {
            if (v.IsImmutable || v.IsRetired) throw new AppraisalRuleException(Loc.T("This version cannot be published again."));
            var sections = await db.Set<AppraisalFormSection>().Where(s => s.FormVersionId == v.Id).ToListAsync(ct);
            var criteria = await db.Set<AppraisalCriterion>().Where(c => c.FormVersionId == v.Id).ToListAsync(ct);
            ValidateSections(sections.Select(s => new AppraisalSectionDraft { Name = s.Name, Kind = s.Kind, Weight = s.Weight, Criteria = criteria.Where(c => c.SectionId == s.Id).Select(c => new AppraisalCriterionDraft { Name = c.CriterionName, Guidance = c.RatingGuidance, Weight = c.WeightPercentage, Minimum = c.MinScore, Maximum = c.MaxScore }).ToList() }).ToList());
            v.IsImmutable = true; v.PublishedAt = DateTimeOffset.UtcNow; v.PublishedBy = actor.UserId; v.StatusId = await FormStatus("PUBLISHED", ct);
        }
        else { if (!v.IsImmutable || v.IsRetired) throw new AppraisalRuleException(Loc.T("Only a published current template can be retired.")); v.IsRetired = true; }
        Stamp(v, actor); Audit("AppraisalTemplate", v.Id, op, actor, after: new { v.VersionNo, reason }); return v.Id;
    }
    private async Task<HashSet<long>> EligibleReviewerIds(long company, CancellationToken ct, bool finalizer = false)
    {
        var today=await time.GetTodayAsync(ct);
        var memberships=await (from u in db.Users join e in db.Employees on u.EmployeeId equals e.Id join membership in db.UserRoles on u.Id equals membership.UserId join role in db.Roles on membership.RoleId equals role.Id
            where e.CompanyId==company&&e.IsActive&&e.DeletedAt==null&&u.IsActive&&u.DeletedAt==null&&u.LockedAt==null&&membership.CompanyId==company&&membership.ValidFrom<=today&&(membership.ValidUntil==null||membership.ValidUntil>=today)&&role.IsActive&&role.DeletedAt==null
            select new{Employee=e.Id,membership.RoleId}).Distinct().ToListAsync(ct);
        var modules=await db.Modules.Where(m=>(finalizer?m.RouteSlug=="staff-scorecard":(m.RouteSlug=="team-scorecards"||m.RouteSlug=="team-appraisals"||m.RouteSlug=="review-subordinates"))&&m.IsActive&&m.DeletedAt==null).Select(m=>m.Id).ToListAsync(ct);
        var grants=await db.RoleModulePermissions.Where(p=>p.CompanyId==company&&modules.Contains(p.ModuleId)&&p.CanView).ToListAsync(ct);
        var actions=await (from p in db.RoleModuleActionPermissions join a in db.ModuleActions on p.ModuleActionId equals a.Id where p.CompanyId==company&&p.IsAllowed&&modules.Contains(a.ModuleId)&&a.IsActive&&a.DeletedAt==null select new{p.RoleId,a.ModuleId,a.ActionCode}).ToListAsync(ct);
        var result=new HashSet<long>();
        foreach(var employee in memberships.GroupBy(x=>x.Employee)){
            var roles=employee.Select(x=>x.RoleId).ToHashSet();
            foreach(var module in modules){
                var saved=grants.Where(p=>p.ModuleId==module&&roles.Contains(p.RoleId)).ToList();
                var allowed=actions.Where(a=>a.ModuleId==module&&roles.Contains(a.RoleId)).Select(a=>a.ActionCode).ToHashSet();
                if(saved.Any(p=>p.CanApprove)&&saved.Any(p=>p.CanViewSensitive)&&(finalizer?allowed.Contains("appraisal.finalize"):(saved.Any(p=>p.CanEdit)&&allowed.Contains("appraisal.goals.agree")&&allowed.Contains("appraisal.manager.submit")))){result.Add(employee.Key);break;}
            }
        }
        return result;
    }
    public async Task<IReadOnlySet<long>> ReviewerIdsAsync(string slug,CancellationToken ct=default)
    {
        var actor=await AccessAsync(slug,ct);if(slug!="appraisal-cycles")throw new UnauthorizedAccessException();
        return await EligibleReviewerIds(actor.CompanyId,ct);
    }
    public async Task<IReadOnlySet<long>> FinalizerIdsAsync(string slug,CancellationToken ct=default)
    {var actor=await AccessAsync(slug,ct);if(slug!="appraisal-cycles")throw new UnauthorizedAccessException();return await EligibleReviewerIds(actor.CompanyId,ct,true);}
    private async Task ValidateFinalizer(long? finalizer,long employee,long reviewer,long company,CancellationToken ct)
    {
        if(finalizer is null)return;
        if(finalizer==employee||finalizer==reviewer)throw new AppraisalRuleException(Loc.T("HR finalizer must differ from the employee and reviewer."));
        if(!(await EligibleReviewerIds(company,ct,true)).Contains(finalizer.Value))throw new AppraisalRuleException(Loc.T("Choose an active company HR finalizer with sensitive-content, approval and finalization permissions."));
    }
    private async Task<long> AssignFinalizer(AppraisalActor actor,AppraisalEdit input,CancellationToken ct)
    {
        Setup(actor,"edit","reassign");var a=await Reviews(actor.CompanyId).SingleOrDefaultAsync(a=>a.Id==input.Id,ct)??throw new KeyNotFoundException();CheckVersion(a.RowVersion,input.Version);
        if(a.WorkflowVersion!=2||a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" or "CANCELLED")throw new AppraisalRuleException(Loc.T("Only unfinished current appraisals can change HR finalizer."));
        if(input.HrFinalizerId is null)throw new AppraisalRuleException(Loc.T("Choose an HR finalizer."));
        await ValidateFinalizer(input.HrFinalizerId,a.EmployeeId,a.SupervisorId,actor.CompanyId,ct);
        var reason=Required(input.Reason, Loc.T("a reason"));var previous=a.AssignedHrEmployeeId;a.AssignedHrEmployeeId=input.HrFinalizerId;Stamp(a,actor);
        Audit("Appraisal",a.Id,"HR finalizer assignment",actor,new{hrEmployeeId=previous},new{hrEmployeeId=a.AssignedHrEmployeeId,reason});
        // Resolve old HR task routing and generate fresh tasks using the existing outbox.
        if(a.WorkflowState=="HR_REVIEW" && previous != a.AssignedHrEmployeeId){
            var tasks=await db.NotificationRecipients.Where(n=>n.CompanyId==actor.CompanyId&&n.EntityType==nameof(Appraisal)&&n.EntityId==a.Id&&n.RequiresAction&&n.ResolvedAt==null).ToListAsync(ct);
            foreach(var task in tasks)task.ResolvedAt=DateTimeOffset.UtcNow;
            db.NotificationEvents.Add(new(){OperationId=Guid.NewGuid(),EntityType=nameof(Appraisal),EntityId=a.Id,State=$"{a.ReviewRevision}:{a.WorkflowState}:REASSIGNED",CreatedAt=DateTimeOffset.UtcNow,NextAttemptAt=DateTimeOffset.UtcNow});
            QueueAssignmentNotice(a, "hr", previous, previous: true);
        }
        else if (previous != a.AssignedHrEmployeeId)
            QueueAssignmentNotice(a, "hr", a.AssignedHrEmployeeId, previous: false);
        return a.Id;
    }
    private async Task Reviewer(long reviewer, long subject, long company, CancellationToken ct)
    {
        if(reviewer==subject)throw new AppraisalRuleException(Loc.T("Assign a different employee as reviewer."));
        await ActiveStaff(reviewer,company,ct);
        if(!(await EligibleReviewerIds(company,ct)).Contains(reviewer))throw new AppraisalRuleException(Loc.T("The reviewer needs explicit company review, sensitive-content, goal-agreement and manager-submission permissions."));
    }
    private async Task<long> AssignMany(AppraisalActor actor,AppraisalEdit input,CancellationToken ct)
    {
        Setup(actor,"edit","assign");
        if(input.EmployeeIds.Count is <1 or >100||input.EmployeeIds.Distinct().Count()!=input.EmployeeIds.Count)throw new AppraisalRuleException(Loc.T("Select 1–100 different employees."));
        if(input.EmployeeIds.Contains(input.ReviewerId))throw new AppraisalRuleException(Loc.T("The reviewer cannot review their own appraisal."));
        var cycle=await Cycle(input.CycleId,actor,ct);CheckVersion(cycle.RowVersion,input.Version);
        await Reviewer(input.ReviewerId,0,actor.CompanyId,ct);
        // ExecuteAsync owns the transaction: any invalid employee rolls back the entire batch.
        foreach(var employee in input.EmployeeIds)
            await Assign(actor,new(){CycleId=cycle.Id,Version=Convert.ToBase64String(cycle.RowVersion),EmployeeId=employee,ReviewerId=input.ReviewerId,HrFinalizerId=input.HrFinalizerId},ct,true);
        return cycle.Id;
    }
    private async Task<long> Assign(AppraisalActor actor, AppraisalEdit i, CancellationToken ct, bool reviewerChecked = false)
    {
        Setup(actor, "edit", "assign"); var c = await Cycle(i.CycleId, actor, ct); CheckVersion(c.RowVersion, i.Version);
        if (c.WorkflowVersion != 2 || c.WorkflowState is not ("DRAFT" or "OPEN")) throw new AppraisalRuleException(Loc.T("Assign employees to a draft or open workflow cycle."));
        await ActiveStaff(i.EmployeeId, actor.CompanyId, ct); if(!reviewerChecked)await Reviewer(i.ReviewerId, i.EmployeeId, actor.CompanyId, ct);
        if (await db.Set<Appraisal>().AnyAsync(a => a.AppraisalCycleId == c.Id && a.EmployeeId == i.EmployeeId, ct)) throw new AppraisalRuleException(Loc.T("This employee already has an appraisal in this cycle."));
        await ValidateFinalizer(i.HrFinalizerId,i.EmployeeId,i.ReviewerId,actor.CompanyId,ct);
        var a = new Appraisal { AssignedHrEmployeeId=i.HrFinalizerId, AppraisalCycleId = c.Id, EmployeeId = i.EmployeeId, SupervisorId = i.ReviewerId, FormVersionId = c.TemplateVersionId ?? throw new AppraisalRuleException(Loc.T("Choose a published cycle template first.")), StatusId = await Status("GOAL_DRAFT", ct), WorkflowVersion = 2, WorkflowState = "GOAL_DRAFT" };
        db.Add(a); Stamp(a, actor, true); Stamp(c, actor); await db.SaveChangesAsync(ct);
        var agreement = new AppraisalGoalAgreement { AppraisalId = a.Id, Revision = 1 }; db.Add(agreement); Stamp(agreement, actor, true); await db.SaveChangesAsync(ct); a.GoalAgreementId = agreement.Id;
        Audit("Appraisal", a.Id, "Create participant assignment", actor, after: new { a.EmployeeId, a.SupervisorId, a.AssignedHrEmployeeId, a.AppraisalCycleId, a.FormVersionId });
        db.Add(new AppraisalStatusHistory { AppraisalId = a.Id, NewStatusId = a.StatusId, ChangedBy = actor.UserId, Remarks = "Participant assigned" });
        db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(Appraisal), EntityId = a.Id, State = "1:GOAL_DRAFT", CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow }); return a.Id;
    }
}
