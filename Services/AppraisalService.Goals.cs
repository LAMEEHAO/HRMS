using HrmsLogin.Services.Localization;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class AppraisalService
{
    private async Task<long> Objective(AppraisalActor actor, string op, AppraisalEdit i, CancellationToken ct)
    {
        var kind = actor.Access.RouteSlug switch { "corporate-kpi" => "CORPORATE", "site-operational-kpi" => "SITE", _ => throw new UnauthorizedAccessException() };
        AppraisalAuthorization.Operation(actor, op is "publish-objective" or "archive-objective" ? "approve" : i.Id == 0 ? "create" : "edit", op is "publish-objective" or "archive-objective" ? "objective.publish" : null);
        var cycle = await Cycle(i.CycleId, actor, ct);
        if (cycle.WorkflowVersion != 2 || cycle.WorkflowState == "CLOSED") throw new AppraisalRuleException(Loc.T("Use a draft or open workflow cycle."));
        if (kind == "SITE") await ActiveStaff(i.EmployeeId, actor.CompanyId, ct);
        if (kind == "SITE" && !await db.BranchSites.AnyAsync(b => b.Id == i.BranchId && b.CompanyId == actor.CompanyId && b.IsActive && b.DeletedAt == null, ct)) throw new AppraisalRuleException(Loc.T("Select an active branch in this company."));
        AppraisalGoal goal;
        if (i.Id == 0)
        {
            if (op != "save-objective") throw new AppraisalRuleException(Loc.T("Save a draft objective first."));
            if (kind == "CORPORATE") await ActiveStaff(i.EmployeeId, actor.CompanyId, ct);
            goal = new() { CompanyId = actor.CompanyId, CycleId = cycle.Id, Kind = kind, OwnerEmployeeId = i.EmployeeId, BranchId = kind == "SITE" ? i.BranchId : null }; db.Add(goal); Stamp(goal, actor, true); await db.SaveChangesAsync(ct);
        }
        else
        {
            goal = await db.Set<AppraisalGoal>().SingleOrDefaultAsync(g => g.Id == i.Id && g.CompanyId == actor.CompanyId && g.Kind == kind && g.DeletedAt == null, ct) ?? throw new KeyNotFoundException();
            CheckVersion(goal.RowVersion, i.Version); if (goal.CycleId != cycle.Id) throw new AppraisalRuleException(Loc.T("An objective cannot be moved to a different cycle.")); Stamp(goal, actor);
        }
        if (goal.ArchivedAt.HasValue) throw new AppraisalRuleException(Loc.T("Archived KPIs are read-only."));
        if (op == "archive-objective")
        {
            if (kind != "CORPORATE") throw new UnauthorizedAccessException();
            var reason = Required(i.Reason, Loc.T("an archive reason"));
            goal.ArchivedAt = DateTimeOffset.UtcNow;
            Audit("AppraisalGoal", goal.Id, "Archive corporate KPI", actor, after: new { reason, goal.ArchivedAt });
            return goal.Id;
        }
        if (op == "objective-progress")
        {
            var published = await db.Set<AppraisalGoalVersion>().SingleOrDefaultAsync(v => v.Id == goal.PublishedVersionId, ct) ?? throw new AppraisalRuleException(Loc.T("Publish the objective before updating progress."));
            if (!published.IsPublished) throw new AppraisalRuleException(Loc.T("Publish this objective before updating progress."));
            if (published.RollupMode != "MANUAL") throw new AppraisalRuleException(Loc.T("Update the linked site KPIs to change this actual."));
            var actual = i.Actual;
            var parentMode = kind == "SITE" && published.ParentVersionId.HasValue
                ? await db.Set<AppraisalGoalVersion>().Where(v => v.Id == published.ParentVersionId).Select(v => v.RollupMode).SingleAsync(ct)
                : "MANUAL";
            if (parentMode == "RATE")
            {
                if (i.Numerator is not decimal numerator || i.Denominator is not decimal denominator ||
                    numerator < 0 || denominator <= 0 || numerator > denominator || denominator > 1000000000m ||
                    decimal.Round(numerator, 6) != numerator || decimal.Round(denominator, 6) != denominator)
                    throw new AppraisalRuleException(Loc.T("Enter a valid numerator and positive denominator, with up to six decimal places."));
                actual = Math.Round(100 * numerator / denominator, 6);
            }
            else if (i.Numerator.HasValue || i.Denominator.HasValue)
                throw new AppraisalRuleException(Loc.T("Counts are only accepted for a linked rate KPI."));
            if (actual is < 0 or > 1000000000m) throw new AppraisalRuleException(Loc.T("Enter a non-negative actual result up to 1,000,000,000."));
            if (published.Direction == "MILESTONE" && actual is not (null or 0 or 1)) throw new AppraisalRuleException(Loc.T("Milestone results use 0 or 1."));
            var before = goal.ProgressActual;
            goal.ProgressActual = actual;
            RecordMeasurement(actor, published.Id, actual, i.Numerator, i.Denominator);
            Audit("AppraisalGoal", goal.Id, "Objective progress", actor, new { actual = before }, new { actual, i.Numerator, i.Denominator, note = i.Comments });
            if (kind == "SITE" && published.ParentVersionId is long parentId)
            {
                await db.SaveChangesAsync(ct);
                await RefreshCorporateRollup(parentId, actor, ct);
            }
            return goal.Id;
        }
        var current = goal.CurrentVersionId.HasValue ? await db.Set<AppraisalGoalVersion>().SingleAsync(v => v.Id == goal.CurrentVersionId, ct) : null;
        if (op == "publish-objective")
        {
            if (current == null || current.IsPublished) throw new AppraisalRuleException(Loc.T("Save a new objective draft before publishing."));
            var reason = Required(i.Reason, Loc.T("a publication reason"));
            var previousVersionId = goal.PublishedVersionId;
            var previousActual = goal.ProgressActual;
            var previous = previousVersionId.HasValue
                ? await db.Set<AppraisalGoalVersion>().SingleAsync(v => v.Id == previousVersionId, ct) : null;
            if (previous != null && (!SameMeasurement(previous, current) ||
                (kind == "SITE" && previous.ParentVersionId != current.ParentVersionId)))
                goal.ProgressActual = null;
            if (kind == "SITE" && previous != null && goal.ProgressActual.HasValue && current.ParentVersionId is long parentVersionId)
            {
                var parentMode = await db.Set<AppraisalGoalVersion>().Where(v => v.Id == parentVersionId)
                    .Select(v => v.RollupMode).SingleAsync(ct);
                if (parentMode != "MANUAL")
                {
                    var reading = await db.Set<AppraisalKpiMeasurement>().AsNoTracking()
                        .Where(m => m.GoalVersionId == previous.Id).OrderByDescending(m => m.Id).FirstOrDefaultAsync(ct);
                    if (reading?.Actual != null)
                        db.Add(new AppraisalKpiMeasurement
                        {
                            GoalVersionId = current.Id, Actual = reading.Actual, Numerator = reading.Numerator,
                            Denominator = reading.Denominator, RecordedAt = reading.RecordedAt, RecordedBy = reading.RecordedBy
                        });
                    else
                        goal.ProgressActual = null;
                }
            }
            var beforePublication = GoalAuditSnapshot(goal, previous, previousActual);
            current.IsPublished = true;
            Stamp(current, actor);
            goal.PublishedVersionId = current.Id;
            if (kind == "CORPORATE" && current.RollupMode != "MANUAL" ||
                kind == "SITE" && (current.ParentVersionId.HasValue || previous?.ParentVersionId != null))
            {
                await db.SaveChangesAsync(ct);
                if (kind == "CORPORATE")
                    await RefreshCorporateRollup(current.Id, actor, ct);
                else
                {
                    if (previous?.ParentVersionId is long oldParent && oldParent != current.ParentVersionId)
                        await RefreshCorporateRollup(oldParent, actor, ct);
                    if (current.ParentVersionId is long newParent)
                        await RefreshCorporateRollup(newParent, actor, ct);
                }
            }
            Audit("AppraisalGoal", goal.Id, "Publish objective", actor,
                beforePublication, GoalAuditSnapshot(goal, current, goal.ProgressActual, reason));
            return goal.Id;
        }
        if (kind == "SITE" && goal.PublishedVersionId.HasValue && (goal.OwnerEmployeeId != i.EmployeeId || goal.BranchId != i.BranchId))
            throw new AppraisalRuleException(Loc.T("A published objective keeps its owner and site. Create a new objective to change that identity."));
        var previousOwnerId = goal.OwnerEmployeeId;
        if (kind == "CORPORATE" && previousOwnerId != i.EmployeeId)
            await ActiveStaff(i.EmployeeId, actor.CompanyId, ct);
        var beforeDraft = GoalAuditSnapshot(goal, current);
        var version = await WriteGoalVersion(goal, current, actor, i, null, cycle, ct);
        goal.CurrentVersionId = version.Id;
        goal.OwnerEmployeeId = i.EmployeeId;
        goal.BranchId = kind == "SITE" ? i.BranchId : null;
        Audit("AppraisalGoal", goal.Id, i.Id == 0 ? "Create objective draft" : "Save objective draft",
            actor, beforeDraft, GoalAuditSnapshot(goal, version));
        return goal.Id;
    }
    private static object? GoalAuditSnapshot(AppraisalGoal goal, AppraisalGoalVersion? version, decimal? actual = null, string? reason = null)
        => version == null ? null : new
        {
            version.Title,
            version.Description,
            version.Target,
            version.Unit,
            version.Direction,
            version.Weight,
            version.DueDate,
            version.IsRequired,
            version.SectionId,
            version.ParentVersionId,
            version.RollupMode,
            version.VersionNo,
            goal.OwnerEmployeeId,
            goal.BranchId,
            actual,
            reason
        };

    private async Task<AppraisalGoalVersion> WriteGoalVersion(AppraisalGoal goal, AppraisalGoalVersion? current, AppraisalActor actor, AppraisalEdit i, long? agreement, AppraisalCycle cycle, CancellationToken ct)
    {
        if (i.Direction is not ("HIGHER" or "LOWER" or "MILESTONE") || i.Target <= 0 || i.Target > 1000000000m || i.Weight <= 0 || i.Weight > 100 || i.DueDate < cycle.PeriodStart || i.DueDate > cycle.FinalizationDue)
            throw new AppraisalRuleException(Loc.T("Use a positive target, a 0–100% weight, a valid direction and a due date within the cycle and finalization deadline."));
        if (i.Description?.Length > 2000 || i.Unit?.Length > 50) throw new AppraisalRuleException(Loc.T("Check the goal description and unit lengths."));
        if (i.ParentVersionId.HasValue)
        {
            var parent = await (from candidate in db.Set<AppraisalGoalVersion>() join g in db.Set<AppraisalGoal>() on candidate.GoalId equals g.Id where candidate.Id == i.ParentVersionId && candidate.IsPublished && g.CompanyId == actor.CompanyId && g.CycleId == goal.CycleId && g.DeletedAt == null select new { candidate.Id, candidate.RollupMode, candidate.Unit, g.Kind, g.BranchId, g.ArchivedAt }).SingleOrDefaultAsync(ct);
            if (parent == null || parent.Id == current?.Id || parent.Kind == "EMPLOYEE" || (goal.Kind == "CORPORATE") || (goal.Kind == "SITE" && parent.Kind != "CORPORATE")) throw new AppraisalRuleException(Loc.T("Choose a published parent objective in this company/cycle with a valid objective hierarchy."));
            if (parent.ArchivedAt.HasValue && current?.ParentVersionId != parent.Id)
                throw new AppraisalRuleException(Loc.T("Choose an active parent KPI."));
            if (goal.Kind == "SITE" && parent.RollupMode != "MANUAL" &&
                (!string.Equals(i.Unit?.Trim(), parent.Unit.Trim(), StringComparison.OrdinalIgnoreCase) || i.Direction == "MILESTONE"))
                throw new AppraisalRuleException(Loc.T("Use the corporate KPI unit and a numeric measurement for the site contribution."));
            if (goal.Kind == "EMPLOYEE" && parent.Kind == "SITE")
            {
                var branch = await db.Employees.Where(e => e.Id == goal.OwnerEmployeeId).Select(e => e.BranchId).SingleAsync(ct);
                if (branch != parent.BranchId) throw new AppraisalRuleException(Loc.T("The site objective belongs to a different employee branch."));
            }
        }
        if (goal.Kind == "CORPORATE" && (i.RollupMode is not ("MANUAL" or "SUM" or "RATE") ||
            i.RollupMode != "MANUAL" && i.Direction == "MILESTONE" || i.RollupMode == "RATE" && (i.Unit?.Trim() != "%" || i.Target > 100)))
            throw new AppraisalRuleException(Loc.T("Use a numeric KPI for site rollups. Rate rollups require the % unit and a target up to 100."));

        var v = current;
        if (v == null || v.IsPublished || v.AgreementId != agreement)
        {
            var next = (await db.Set<AppraisalGoalVersion>().Where(x => x.GoalId == goal.Id).MaxAsync(x => (int?)x.VersionNo, ct) ?? 0) + 1;
            v = new() { GoalId = goal.Id, VersionNo = next, AgreementId = agreement }; db.Add(v); Stamp(v, actor, true);
        }
        else Stamp(v, actor);
        v.Title = Required(i.Name, Loc.T("a goal title"), 200); v.Description = i.Description; v.Direction = i.Direction; v.Unit = i.Unit?.Trim()??""; v.Target = i.Direction == "MILESTONE" ? 1 : i.Target;
        v.RollupMode = goal.Kind == "CORPORATE" ? i.RollupMode : "MANUAL";
        v.Weight = i.Weight; v.DueDate = i.DueDate; v.IsRequired = i.IsRequired; v.ParentVersionId = i.ParentVersionId; v.SectionId = goal.Kind == "EMPLOYEE" ? i.SectionId : null;
        await db.SaveChangesAsync(ct); return v;
    }
    private async Task<long> SaveGoal(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        AppraisalAuthorization.Operation(actor, "edit"); var a = await Review(i.Id, actor, ct); NewWorkflow(a); CheckVersion(a.RowVersion, i.Version);
        var cycle = await Cycle(a.AppraisalCycleId, actor, ct);
        if (cycle.WorkflowState != "OPEN" || a.WorkflowState != "GOAL_DRAFT") throw new AppraisalRuleException(Loc.T("Goal definitions can be edited only during goal preparation in an open cycle."));
        if (actor.Access.RouteSlug == "staff-scorecard") AppraisalAuthorization.Operation(actor, "edit", "goals.change");
        if (AppraisalAuthorization.IsOwn(actor.Access.RouteSlug)) await ActiveStaff(a.EmployeeId, actor.CompanyId, ct);
        var kpiSections = db.Set<AppraisalFormSection>().Where(s =>
            s.FormVersionId == a.FormVersionId && s.Kind == "KPI" && s.DeletedAt == null);
        if (await kpiSections.AnyAsync(ct))
        {
            if (!await kpiSections.AnyAsync(s => s.Id == i.SectionId, ct))
                throw new AppraisalRuleException(Loc.T("Select a KPI section from this appraisal's template."));
        }
        else
        {
            // A written goal participates in agreement, while rating criteria determine the score.
            i.SectionId = null;
            i.ParentVersionId = null;
            i.Direction = "MILESTONE";
            i.Target = 1;
            i.Weight = 100;
            i.Unit = null;
            i.IsRequired = false;
            i.DueDate = cycle.FinalizationDue ?? cycle.PeriodEnd;
        }
        var agreement = await db.Set<AppraisalGoalAgreement>().SingleAsync(x => x.Id == a.GoalAgreementId, ct);
        if (agreement.State != "DRAFT") throw new AppraisalRuleException(Loc.T("The submitted goal set is locked."));
        AppraisalGoal goal;
        if (i.GoalId == 0)
        {
            if ((await AgreedGoals(a, ct)).Count >= 100) throw new AppraisalRuleException(Loc.T("An appraisal supports up to 100 goals."));
            goal = new() { CompanyId = actor.CompanyId, CycleId = a.AppraisalCycleId, Kind = "EMPLOYEE", OwnerEmployeeId = a.EmployeeId, AppraisalId = a.Id }; db.Add(goal); Stamp(goal, actor, true); await db.SaveChangesAsync(ct);
        }
        else
        {
            goal = await db.Set<AppraisalGoal>().SingleOrDefaultAsync(g => g.Id == i.GoalId && g.AppraisalId == a.Id && g.CompanyId == actor.CompanyId && g.DeletedAt == null, ct) ?? throw new KeyNotFoundException(); Stamp(goal, actor);
        }
        var current = goal.CurrentVersionId.HasValue ? await db.Set<AppraisalGoalVersion>().SingleAsync(v => v.Id == goal.CurrentVersionId, ct) : null;
        var before = GoalAuditSnapshot(goal, current);
        var version = await WriteGoalVersion(goal, current, actor, i, agreement.Id, cycle, ct);
        goal.CurrentVersionId = version.Id;
        Stamp(a, actor);
        Audit("AppraisalGoal", goal.Id, i.GoalId == 0 ? "Create employee goal" : "Save employee goal",
            actor, before, GoalAuditSnapshot(goal, version));
        return a.Id;
    }
    private async Task<long> RemoveGoal(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        AppraisalAuthorization.Operation(actor, "edit"); var a = await Review(i.Id, actor, ct); NewWorkflow(a); CheckVersion(a.RowVersion, i.Version);
        if (a.WorkflowState != "GOAL_DRAFT" || (await Cycle(a.AppraisalCycleId, actor, ct)).WorkflowState != "OPEN") throw new AppraisalRuleException(Loc.T("Only goal-preparation drafts can be removed."));
        if (actor.Access.RouteSlug == "staff-scorecard") AppraisalAuthorization.Operation(actor, "edit", "goals.change");
        var version = await db.Set<AppraisalGoalVersion>().SingleOrDefaultAsync(v => v.GoalId == i.GoalId && v.AgreementId == a.GoalAgreementId && !v.IsRemoved && db.Set<AppraisalGoal>().Any(g => g.Id == v.GoalId && g.AppraisalId == a.Id && g.CompanyId == actor.CompanyId), ct) ?? throw new KeyNotFoundException();
        var reason = Required(i.Reason, Loc.T("a removal reason"));
        var wasRemoved = version.IsRemoved;
        version.IsRemoved = true;
        Stamp(version, actor);
        Stamp(a, actor);
        Audit("AppraisalGoal", i.GoalId, "Remove goal from draft", actor,
            before: new { IsRemoved = wasRemoved },
            after: new { appraisalId = a.Id, versionId = version.Id, version.IsRemoved, reason });
        return a.Id;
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
