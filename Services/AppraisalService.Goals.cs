using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class AppraisalService
{
    private async Task<long> Objective(AppraisalActor actor, string op, AppraisalEdit i, CancellationToken ct)
    {
        var kind = actor.Access.RouteSlug switch { "corporate-kpi" => "CORPORATE", "site-operational-kpi" => "SITE", _ => throw new UnauthorizedAccessException() };
        AppraisalAuthorization.Operation(actor, op == "publish-objective" ? "approve" : i.Id == 0 ? "create" : "edit", op == "publish-objective" ? "objective.publish" : null);
        var cycle = await Cycle(i.CycleId, actor, ct);
        if (cycle.WorkflowVersion != 2 || cycle.WorkflowState == "CLOSED") throw new AppraisalRuleException("Use a draft or open workflow cycle.");
        await ActiveStaff(i.EmployeeId, actor.CompanyId, ct);
        if (kind == "SITE" && !await db.BranchSites.AnyAsync(b => b.Id == i.BranchId && b.CompanyId == actor.CompanyId && b.IsActive && b.DeletedAt == null, ct)) throw new AppraisalRuleException("Select an active branch in this company.");
        AppraisalGoal goal;
        if (i.Id == 0)
        {
            if (op != "save-objective") throw new AppraisalRuleException("Save a draft objective first.");
            goal = new() { CompanyId = actor.CompanyId, CycleId = cycle.Id, Kind = kind, OwnerEmployeeId = i.EmployeeId, BranchId = kind == "SITE" ? i.BranchId : null }; db.Add(goal); Stamp(goal, actor, true); await db.SaveChangesAsync(ct);
        }
        else
        {
            goal = await db.Set<AppraisalGoal>().SingleOrDefaultAsync(g => g.Id == i.Id && g.CompanyId == actor.CompanyId && g.Kind == kind && g.DeletedAt == null, ct) ?? throw new KeyNotFoundException();
            CheckVersion(goal.RowVersion, i.Version); if (goal.CycleId != cycle.Id) throw new AppraisalRuleException("An objective cannot be moved to a different cycle."); Stamp(goal, actor);
        }
        if (op == "objective-progress")
        {
            if (i.Actual is < 0 || i.Actual > 1000000000m) throw new AppraisalRuleException("Enter a non-negative actual result up to 1,000,000,000.");
            var published = await db.Set<AppraisalGoalVersion>().SingleOrDefaultAsync(v => v.Id == goal.PublishedVersionId, ct) ?? throw new AppraisalRuleException("Publish the objective before updating progress.");
            if (!published.IsPublished) throw new AppraisalRuleException("Publish this objective before updating progress.");
            if (published.Direction == "MILESTONE" && i.Actual is not (null or 0 or 1)) throw new AppraisalRuleException("Milestone results use 0 or 1.");
            var before = goal.ProgressActual; goal.ProgressActual = i.Actual; Audit("AppraisalGoal", goal.Id, "Objective progress", actor, new { actual = before }, new { actual = goal.ProgressActual }); return goal.Id;
        }
        var current = goal.CurrentVersionId.HasValue ? await db.Set<AppraisalGoalVersion>().SingleAsync(v => v.Id == goal.CurrentVersionId, ct) : null;
        if (op == "publish-objective")
        {
            if (current == null || current.IsPublished) throw new AppraisalRuleException("Save a new objective draft before publishing.");
            current.IsPublished = true; Stamp(current, actor); await db.SaveChangesAsync(ct); goal.PublishedVersionId = current.Id; Audit("AppraisalGoal", goal.Id, "Publish objective", actor, after: new { versionId = current.Id, reason = Required(i.Reason, "a publication reason") }); return goal.Id;
        }
        if (goal.PublishedVersionId.HasValue && (goal.OwnerEmployeeId != i.EmployeeId || (kind == "SITE" && goal.BranchId != i.BranchId)))
            throw new AppraisalRuleException("A published objective keeps its owner and site. Create a new objective to change that identity.");
        var version = await WriteGoalVersion(goal, current, actor, i, null, cycle, ct); goal.CurrentVersionId = version.Id;
        goal.OwnerEmployeeId = i.EmployeeId; goal.BranchId = kind == "SITE" ? i.BranchId : null;
        Audit("AppraisalGoal", goal.Id, "Save objective draft", actor, before: new { versionId = current?.Id, target = current?.Target }, after: new { versionId = version.Id, goal.Kind, target = version.Target }); return goal.Id;
    }
    private async Task<AppraisalGoalVersion> WriteGoalVersion(AppraisalGoal goal, AppraisalGoalVersion? current, AppraisalActor actor, AppraisalEdit i, long? agreement, AppraisalCycle cycle, CancellationToken ct)
    {
        if (i.Direction is not ("HIGHER" or "LOWER" or "MILESTONE") || i.Target <= 0 || i.Target > 1000000000m || i.Weight <= 0 || i.Weight > 100 || i.DueDate < cycle.PeriodStart || i.DueDate > cycle.FinalizationDue)
            throw new AppraisalRuleException("Use a positive target, a 0–100% weight, a valid direction and a due date within the cycle and finalization deadline.");
        if (i.Description?.Length > 2000 || i.Unit?.Length > 50) throw new AppraisalRuleException("Check the goal description and unit lengths.");
        if (i.ParentVersionId.HasValue)
        {
            var parent = await (from candidate in db.Set<AppraisalGoalVersion>() join g in db.Set<AppraisalGoal>() on candidate.GoalId equals g.Id where candidate.Id == i.ParentVersionId && candidate.IsPublished && g.CompanyId == actor.CompanyId && g.CycleId == goal.CycleId && g.DeletedAt == null select new { candidate.Id, g.Kind, g.BranchId, GoalId = g.Id }).SingleOrDefaultAsync(ct);
            if (parent == null || parent.Id == current?.Id || parent.Kind == "EMPLOYEE" || (goal.Kind == "CORPORATE") || (goal.Kind == "SITE" && parent.Kind != "CORPORATE")) throw new AppraisalRuleException("Choose a published parent objective in this company/cycle with a valid objective hierarchy.");
            if (goal.Kind == "EMPLOYEE" && parent.Kind == "SITE")
            {
                var branch = await db.Employees.Where(e => e.Id == goal.OwnerEmployeeId).Select(e => e.BranchId).SingleAsync(ct);
                if (branch != parent.BranchId) throw new AppraisalRuleException("The site objective belongs to a different employee branch.");
            }
        }
        var v = current;
        if (v == null || v.IsPublished || v.AgreementId != agreement)
        {
            var next = (await db.Set<AppraisalGoalVersion>().Where(x => x.GoalId == goal.Id).MaxAsync(x => (int?)x.VersionNo, ct) ?? 0) + 1;
            v = new() { GoalId = goal.Id, VersionNo = next, AgreementId = agreement }; db.Add(v); Stamp(v, actor, true);
        }
        else Stamp(v, actor);
        v.Title = Required(i.Name, "a goal title", 200); v.Description = i.Description; v.Direction = i.Direction; v.Unit = i.Unit?.Trim()??""; v.Target = i.Direction == "MILESTONE" ? 1 : i.Target;
        v.Weight = i.Weight; v.DueDate = i.DueDate; v.IsRequired = i.IsRequired; v.ParentVersionId = i.ParentVersionId; v.SectionId = goal.Kind == "EMPLOYEE" ? i.SectionId : null;
        await db.SaveChangesAsync(ct); return v;
    }
    private async Task<long> SaveGoal(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        AppraisalAuthorization.Operation(actor, "edit"); var a = await Review(i.Id, actor, ct); NewWorkflow(a); CheckVersion(a.RowVersion, i.Version);
        var cycle = await Cycle(a.AppraisalCycleId, actor, ct);
        if (cycle.WorkflowState != "OPEN" || a.WorkflowState != "GOAL_DRAFT") throw new AppraisalRuleException("Goal definitions can be edited only during goal preparation in an open cycle.");
        if (actor.Access.RouteSlug == "staff-scorecard") AppraisalAuthorization.Operation(actor, "edit", "goals.change");
        if (AppraisalAuthorization.IsOwn(actor.Access.RouteSlug)) await ActiveStaff(a.EmployeeId, actor.CompanyId, ct);
        if (!await db.Set<AppraisalFormSection>().AnyAsync(s => s.Id == i.SectionId && s.FormVersionId == a.FormVersionId && s.Kind == "KPI", ct)) throw new AppraisalRuleException("Select a KPI section from this appraisal's template.");
        var agreement = await db.Set<AppraisalGoalAgreement>().SingleAsync(x => x.Id == a.GoalAgreementId, ct);
        if (agreement.State != "DRAFT") throw new AppraisalRuleException("The submitted goal set is locked.");
        AppraisalGoal goal;
        if (i.GoalId == 0)
        {
            if ((await AgreedGoals(a, ct)).Count >= 100) throw new AppraisalRuleException("An appraisal supports up to 100 goals.");
            goal = new() { CompanyId = actor.CompanyId, CycleId = a.AppraisalCycleId, Kind = "EMPLOYEE", OwnerEmployeeId = a.EmployeeId, AppraisalId = a.Id }; db.Add(goal); Stamp(goal, actor, true); await db.SaveChangesAsync(ct);
        }
        else
        {
            goal = await db.Set<AppraisalGoal>().SingleOrDefaultAsync(g => g.Id == i.GoalId && g.AppraisalId == a.Id && g.CompanyId == actor.CompanyId && g.DeletedAt == null, ct) ?? throw new KeyNotFoundException(); Stamp(goal, actor);
        }
        var current = goal.CurrentVersionId.HasValue ? await db.Set<AppraisalGoalVersion>().SingleAsync(v => v.Id == goal.CurrentVersionId, ct) : null;
        var version = await WriteGoalVersion(goal, current, actor, i, agreement.Id, cycle, ct); goal.CurrentVersionId = version.Id; Stamp(a, actor);
        Audit("AppraisalGoal", goal.Id, "Save employee goal", actor, after: new { appraisalId = a.Id, versionId = version.Id, agreementId = agreement.Id }); return a.Id;
    }
    private async Task<long> RemoveGoal(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        AppraisalAuthorization.Operation(actor, "edit"); var a = await Review(i.Id, actor, ct); NewWorkflow(a); CheckVersion(a.RowVersion, i.Version);
        if (a.WorkflowState != "GOAL_DRAFT" || (await Cycle(a.AppraisalCycleId, actor, ct)).WorkflowState != "OPEN") throw new AppraisalRuleException("Only goal-preparation drafts can be removed.");
        if (actor.Access.RouteSlug == "staff-scorecard") AppraisalAuthorization.Operation(actor, "edit", "goals.change");
        var version = await db.Set<AppraisalGoalVersion>().SingleOrDefaultAsync(v => v.GoalId == i.GoalId && v.AgreementId == a.GoalAgreementId && !v.IsRemoved && db.Set<AppraisalGoal>().Any(g => g.Id == v.GoalId && g.AppraisalId == a.Id && g.CompanyId == actor.CompanyId), ct) ?? throw new KeyNotFoundException();
        version.IsRemoved = true; Stamp(version, actor); Stamp(a, actor); Audit("AppraisalGoal", i.GoalId, "Remove goal from draft", actor, after: new { appraisalId = a.Id, versionId = version.Id, reason = Required(i.Reason, "a removal reason") }); return a.Id;
    }
    private async Task<List<AppraisalGoalVersion>> AgreedGoals(Appraisal a, CancellationToken ct) => await (from v in db.Set<AppraisalGoalVersion>()
                                                                                                            join g in db.Set<AppraisalGoal>() on v.GoalId equals g.Id
                                                                                                            where g.AppraisalId == a.Id && g.DeletedAt == null && v.AgreementId == a.GoalAgreementId && !v.IsRemoved
                                                                                                            select v).OrderBy(v => v.Id).ToListAsync(ct);
    private async Task NewAgreement(Appraisal a, AppraisalActor actor, CancellationToken ct)
    {
        var old = await AgreedGoals(a, ct);
        var next = (await db.Set<AppraisalGoalAgreement>().Where(g => g.AppraisalId == a.Id).MaxAsync(g => (int?)g.Revision, ct) ?? 0) + 1;
        var agreement = new AppraisalGoalAgreement { AppraisalId = a.Id, Revision = next }; db.Add(agreement); Stamp(agreement, actor, true); await db.SaveChangesAsync(ct);
        a.GoalAgreementId = agreement.Id;
        foreach (var v in old)
        {
            var goal = await db.Set<AppraisalGoal>().SingleAsync(g => g.Id == v.GoalId, ct);
            var revision = new AppraisalGoalVersion { GoalId = v.GoalId, AgreementId = agreement.Id, VersionNo = v.VersionNo + 1, SectionId = v.SectionId, ParentVersionId = v.ParentVersionId, Title = v.Title, Description = v.Description, Direction = v.Direction, Unit = v.Unit, Target = v.Target, Weight = v.Weight, IsRequired = v.IsRequired, DueDate = v.DueDate };
            db.Add(revision); Stamp(revision, actor, true); await db.SaveChangesAsync(ct); goal.CurrentVersionId = revision.Id; Stamp(goal, actor);
        }
    }
}
