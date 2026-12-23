using HrmsLogin.Services.Localization;
using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class AppraisalService
{
    private async Task<long> SaveInputs(AppraisalActor actor, AppraisalEdit i, CancellationToken ct)
    {
        AppraisalAuthorization.Operation(actor, "edit"); var a = await Review(i.Id, actor, ct); NewWorkflow(a); CheckVersion(a.RowVersion, i.Version);
        if ((await Cycle(a.AppraisalCycleId, actor, ct)).WorkflowState != "OPEN") throw new AppraisalRuleException(Loc.T("Assessment inputs are editable only while the cycle is open."));
        var own = AppraisalAuthorization.IsOwn(actor.Access.RouteSlug);
        if (!own && !AppraisalAuthorization.IsTeam(actor.Access.RouteSlug)) throw new UnauthorizedAccessException();
        if (a.WorkflowState != (own ? "SELF_ASSESSMENT" : "MANAGER_REVIEW")) throw new AppraisalRuleException(Loc.T("This assessment stage is locked."));
        if (own) await ActiveStaff(a.EmployeeId, actor.CompanyId, ct); else AppraisalAuthorization.Independent(actor, a);
        var phase = own ? "SELF" : "MANAGER";
        var criterionIds = await db.Set<AppraisalCriterion>().Where(c => c.FormVersionId == a.FormVersionId && c.CriterionKind == "RATING" && c.DeletedAt == null).Select(c => c.Id).ToListAsync(ct);
        var goals = await AgreedGoals(a, ct); var goalIds = goals.Where(g => g.SectionId.HasValue).Select(g => g.Id).ToHashSet();
        if (i.Inputs.Count > 300 || i.Inputs.Select(x => (x.CriterionId, x.GoalVersionId)).Distinct().Count() != i.Inputs.Count) throw new AppraisalRuleException(Loc.T("The assessment contains duplicate or too many inputs."));
        var existingInputs = (await db.Set<AppraisalReviewInput>()
            .Where(x => x.AppraisalId == a.Id && x.Revision == a.ReviewRevision && x.Phase == phase)
            .ToListAsync(ct))
            .ToDictionary(x => (x.CriterionId, x.GoalVersionId));
        foreach (var item in i.Inputs)
        {
            if ((item.CriterionId.HasValue == item.GoalVersionId.HasValue) || (item.CriterionId.HasValue && !criterionIds.Contains(item.CriterionId.Value)) || (item.GoalVersionId.HasValue && !goalIds.Contains(item.GoalVersionId.Value))) throw new AppraisalRuleException(Loc.T("An input does not belong to this appraisal's template or agreed goal set."));
            if (item.Comments?.Length > 8000 || item.NotApplicableReason?.Length > 1000 || item.Value is < 0 or > 1000000000m) throw new AppraisalRuleException(Loc.T("Check the input values and comment lengths."));
            if (item.CriterionId.HasValue && item.Value.HasValue && decimal.Round(item.Value.Value, 2) != item.Value) throw new AppraisalRuleException(Loc.T("Rating values support at most two decimal places."));
            if (item.NotApplicable && (item.Value.HasValue || string.IsNullOrWhiteSpace(item.NotApplicableReason))) throw new AppraisalRuleException(Loc.T("For N/A, clear the value and enter a reason."));
            if (!existingInputs.TryGetValue((item.CriterionId, item.GoalVersionId), out var existing))
            {
                existing = new() { AppraisalId = a.Id, Revision = a.ReviewRevision, Phase = phase, CriterionId = item.CriterionId, GoalVersionId = item.GoalVersionId };
                db.Add(existing);
                existingInputs[(item.CriterionId, item.GoalVersionId)] = existing;
                Stamp(existing, actor, true);
            }
            else Stamp(existing, actor);
            existing.Value = item.Value; existing.NotApplicable = item.NotApplicable; existing.NotApplicableReason = item.NotApplicableReason; existing.Comments = item.Comments;
        }
        if (own) a.EmployeeComments = i.Comments; else a.SupervisorComments = i.Comments; Stamp(a, actor);
        Audit("Appraisal", a.Id, "Save assessment draft", actor, after: new { phase, revision = a.ReviewRevision, itemCount = i.Inputs.Count }); return a.Id;
    }
    private async Task<(AppraisalScoreResult Score, List<AppraisalMeasure> Official, List<AppraisalReviewInput> Inputs)> Calculate(Appraisal a, string phase, CancellationToken ct)
    {
        var template = await db.Set<AppraisalFormVersion>().SingleAsync(v => v.Id == a.FormVersionId, ct);
        if (template.ScoringVersion != 2 || !template.IsImmutable || template.ScoringPolicyJson != AppraisalScoring.Policy) throw new AppraisalRuleException(Loc.T("This appraisal requires its original published scoring configuration."));
        var sections = await db.Set<AppraisalFormSection>().Where(s => s.FormVersionId == a.FormVersionId && s.DeletedAt == null).OrderBy(s => s.DisplayOrder).ToListAsync(ct);
        var criteria = await db.Set<AppraisalCriterion>().Where(c => c.FormVersionId == a.FormVersionId && c.DeletedAt == null).ToListAsync(ct);
        var goals = await AgreedGoals(a, ct);
        var inputs = await db.Set<AppraisalReviewInput>().Where(x => x.AppraisalId == a.Id && x.Revision == a.ReviewRevision && x.Phase == phase && x.DeletedAt == null).ToListAsync(ct);
        var grouped = new List<AppraisalSectionScore>(); var official = new List<AppraisalMeasure>();
        foreach (var s in sections)
        {
            if (s.Kind == "KPI")
            {
                var measures = goals.Where(g => g.SectionId == s.Id).Select(g =>
                { var x = inputs.SingleOrDefault(i => i.GoalVersionId == g.Id); return new AppraisalMeasure(g.Id, g.Weight, x?.Value, g.IsRequired, x?.NotApplicable ?? false, x?.NotApplicableReason, g.Direction, Target: g.Target); }).ToList();
                var value = AppraisalScoring.Section(measures);
                var aggregate = criteria.Single(c => c.SectionId == s.Id && c.CriterionKind == "GOAL_AGGREGATE");
                var item = new AppraisalMeasure(aggregate.Id, 100, value, Direction: "RATING", Maximum: 100);
                grouped.Add(new(s.Id, s.Weight, [item])); official.Add(item with { Weight = s.Weight });
            }
            else
            {
                var measures = criteria.Where(c => c.SectionId == s.Id).Select(c => { var x = inputs.SingleOrDefault(i => i.CriterionId == c.Id); return new AppraisalMeasure(c.Id, c.WeightPercentage, x?.Value, c.IsRequired, x?.NotApplicable ?? false, x?.NotApplicableReason, "RATING", c.MinScore, c.MaxScore); }).ToList();
                _ = AppraisalScoring.Section(measures); grouped.Add(new(s.Id, s.Weight, measures));
                var applicable = measures.Where(m => !m.NotApplicable).Sum(m => m.Weight);
                official.AddRange(measures.Select(m => m with { Weight = m.NotApplicable ? 0 : m.Weight / applicable * s.Weight }));
            }
        }
        return (AppraisalScoring.Calculate(grouped), official, inputs);
    }
    private async Task<List<AppraisalContribution>> PersistOfficial(Appraisal a, List<AppraisalMeasure> official, decimal appraisalWeight, decimal appraisalSubtotal, AppraisalActor actor, CancellationToken ct)
    {
        var contributions = official.Select(x => { var normalized = AppraisalScoring.Normalize(x); var exact = normalized * x.Weight * appraisalWeight / 100; return new AppraisalContribution(x.Id, normalized, exact, AppraisalScoring.Round(exact), 0); }).ToList();
        var residual = appraisalSubtotal - contributions.Sum(x => x.StoredContribution);
        if (residual != 0)
        {
            var highest = contributions.OrderByDescending(x => x.ExactContribution).ThenBy(x => x.Id).First(x => x.StoredContribution + residual is >= 0 and <= 100);
            contributions[contributions.FindIndex(x => x.Id == highest.Id)] = highest with { StoredContribution = highest.StoredContribution + residual, RoundingAdjustment = residual };
        }
        foreach (var item in official)
        {
            var score = await db.Set<AppraisalScore>().SingleOrDefaultAsync(s => s.AppraisalId == a.Id && s.CriterionId == item.Id, ct);
            if (score == null) { score = new() { AppraisalId = a.Id, CriterionId = item.Id }; db.Add(score); Stamp(score, actor, true); } else Stamp(score, actor);
            score.Score = item.NotApplicable ? 0 : item.Value!.Value; score.WeightedScore = contributions.Single(c => c.Id == item.Id).StoredContribution;
            score.SupervisorComments = item.NotApplicable ? "Not applicable; see the released result breakdown." : null;
        }
        await db.SaveChangesAsync(ct); return contributions;
    }
    private async Task AdvanceRevision(Appraisal a, AppraisalActor actor, CancellationToken ct)
    {
        var old = await db.Set<AppraisalReviewInput>().AsNoTracking().Where(x => x.AppraisalId == a.Id && x.Revision == a.ReviewRevision && x.DeletedAt == null).ToListAsync(ct);
        a.ReviewRevision++;
        foreach (var i in old)
        {
            var copy = new AppraisalReviewInput { AppraisalId = a.Id, Revision = a.ReviewRevision, Phase = i.Phase, CriterionId = i.CriterionId, GoalVersionId = i.GoalVersionId, Value = i.Value, NotApplicable = i.NotApplicable, NotApplicableReason = i.NotApplicableReason, Comments = i.Comments }; db.Add(copy); Stamp(copy, actor, true);
        }
        a.AcknowledgedAt = null; Stamp(a, actor);
    }
    private static object SafeInputs(IEnumerable<AppraisalReviewInput> items) => items.Select(x => new { x.CriterionId, x.GoalVersionId, x.Value, x.NotApplicable, x.NotApplicableReason, x.Comments }).ToList();
    private async Task<long> Transition(AppraisalActor actor, string op, AppraisalEdit i, CancellationToken ct)
    {
        var setup = actor.Access.RouteSlug == "appraisal-cycles" && op is "reassign" or "cancel";
        var a = setup ? await Reviews(actor.CompanyId).SingleOrDefaultAsync(a => a.Id == i.Id, ct) ?? throw new KeyNotFoundException() : await Review(i.Id, actor, ct);
        var own = AppraisalAuthorization.IsOwn(actor.Access.RouteSlug); var team = AppraisalAuthorization.IsTeam(actor.Access.RouteSlug); var hr = actor.Access.RouteSlug == "staff-scorecard";
        void Demand(string right, string action, bool scope) { if (!scope) throw new UnauthorizedAccessException(); AppraisalAuthorization.Operation(actor, right, action); }
        var permission = op switch
        {
            "submit-goals" => ("edit", "goals.submit", own),
            "agree-goals" => ("approve", "goals.agree", team),
            "return-goals" => ("approve", "goals.return", team),
            "submit-self" => ("edit", "self.submit", own),
            "submit-manager" => ("approve", "manager.submit", team),
            "finalize" or "release-result" => ("approve", "finalize", hr),
            "acknowledge" => ("edit", "acknowledge", own),
            "return-self" => ("approve", "return", hr || team),
            "return-manager" => ("approve", "return", hr),
            "reopen" => ("approve", "reopen", hr),
            "change-goals" => ("edit", "goals.change", hr),
            "reassign" => ("edit", "reassign", hr || setup),
            "cancel" => ("edit", "cancel", hr || setup),
            "private-note" => ("edit", "private_notes", hr),
            _ => ("", "", false)
        };
        Demand(permission.Item1, permission.Item2, permission.Item3);
        NewWorkflow(a); CheckVersion(a.RowVersion, i.Version);
        if (!AppraisalTransitions.Allows(op, AppraisalTransitions.Stage(a.WorkflowState, a.ReleasedAt))) throw new AppraisalRuleException(Loc.T("This workflow action is not available at the current stage."));
        var cycle = await Cycle(a.AppraisalCycleId, actor, ct);
        if (cycle.WorkflowState != "OPEN" && !((op is "acknowledge" or "release-result") && cycle.WorkflowState == "CLOSED") && !(setup && cycle.WorkflowState == "DRAFT")) throw new AppraisalRuleException(Loc.T("This action requires an open cycle."));
        string Reason() => Required(i.Reason, Loc.T("a reason"));
        switch (op)
        {
            case "submit-goals":
                Demand("edit", "goals.submit", own); await ActiveStaff(a.EmployeeId, actor.CompanyId, ct);
                if (a.WorkflowState != "GOAL_DRAFT") throw new AppraisalRuleException(Loc.T("Only a draft goal set can be submitted."));
                var goals = await AgreedGoals(a, ct);
                if (goals.Count == 0) throw new AppraisalRuleException(Loc.T("Write and save at least one goal before submitting."));
                var sections = await db.Set<AppraisalFormSection>().Where(s => s.FormVersionId == a.FormVersionId && s.Kind == "KPI" && s.DeletedAt == null).ToListAsync(ct);
                foreach (var s in sections) if (!goals.Any(g => g.SectionId == s.Id) || goals.Where(g => g.SectionId == s.Id).Sum(g => g.Weight) != 100) throw new AppraisalRuleException(Loc.T("Agreed goals in each KPI section must have weights totaling 100%."));
                var agreement = await db.Set<AppraisalGoalAgreement>().SingleAsync(g => g.Id == a.GoalAgreementId, ct);
                if (agreement.State != "DRAFT") throw new AppraisalRuleException(Loc.T("The goal set has already been submitted."));
                agreement.State = "SUBMITTED"; agreement.SubmittedBy = actor.UserId; agreement.SubmittedAt = DateTimeOffset.UtcNow; Stamp(agreement, actor);
                await SetState(a, "GOALS_PENDING", actor, "Employee submitted goal set", ct); break;
            case "agree-goals":
            case "return-goals":
                Demand("approve", op == "agree-goals" ? "goals.agree" : "goals.return", team); AppraisalAuthorization.Independent(actor, a);
                if (a.WorkflowState != "GOALS_PENDING") throw new AppraisalRuleException(Loc.T("This goal set is not awaiting agreement."));
                var agreed = await db.Set<AppraisalGoalAgreement>().SingleAsync(g => g.Id == a.GoalAgreementId, ct);
                var reason = Reason(); agreed.State = op == "agree-goals" ? "AGREED" : "RETURNED"; agreed.ReviewedBy = actor.UserId; agreed.ReviewedAt = DateTimeOffset.UtcNow; agreed.Reason = reason; Stamp(agreed, actor);
                if (op == "return-goals") { await db.SaveChangesAsync(ct); await NewAgreement(a, actor, ct); }
                await SetState(a, op == "agree-goals" ? "SELF_ASSESSMENT" : "GOAL_DRAFT", actor, reason, ct, op == "return-goals" ? "RETURNED" : null); break;
            case "submit-self":
                Demand("edit", "self.submit", own);
                if (a.WorkflowState != "SELF_ASSESSMENT") throw new AppraisalRuleException(Loc.T("Self-assessment is not open."));
                await SaveInputs(actor, i, ct); await db.SaveChangesAsync(ct); var self = await Calculate(a, "SELF", ct);
                await Snapshot(a, "SELF", i, actor, new { inputs = SafeInputs(self.Inputs), comments = a.EmployeeComments, goalAgreementId = a.GoalAgreementId }, ct);
                a.SelfSubmittedAt = DateTimeOffset.UtcNow; await SetState(a, "MANAGER_REVIEW", actor, "Employee submitted self-assessment", ct); break;
            case "submit-manager":
                Demand("approve", "manager.submit", team); AppraisalAuthorization.Operation(actor, "edit"); AppraisalAuthorization.Independent(actor, a);
                if (a.WorkflowState != "MANAGER_REVIEW") throw new AppraisalRuleException(Loc.T("Manager review is not open."));
                await SaveInputs(actor, i, ct); await db.SaveChangesAsync(ct); var manager = await Calculate(a, "MANAGER", ct);
                await Snapshot(a, "MANAGER", i, actor, new { inputs = SafeInputs(manager.Inputs), comments = a.SupervisorComments, goalAgreementId = a.GoalAgreementId }, ct);
                a.SupervisorSubmittedAt = DateTimeOffset.UtcNow; a.ManagerSubmittedBy = actor.UserId; await SetState(a, "HR_REVIEW", actor, "Assigned reviewer submitted manager assessment", ct); break;
            case "finalize":
                Demand("approve", "finalize", hr); AppraisalAuthorization.Independent(actor, a, true);
                await ValidateFinalizer(a.AssignedHrEmployeeId,a.EmployeeId,a.SupervisorId,actor.CompanyId,ct);
                if (a.WorkflowState != "HR_REVIEW" || !a.ManagerSubmittedBy.HasValue) throw new AppraisalRuleException(Loc.T("Only a submitted manager review can be finalized."));
                var scored = await Calculate(a, "MANAGER", ct); a.TotalScore = scored.Score.Total;
                TaskScoreBreakdown? taskPerformance = null;
                if (await AppraisalTaskService.ReadyAsync(db, ct))
                    taskPerformance = await AppraisalTaskService.ScoreAsync(db, actor.CompanyId, a.AppraisalCycleId,
                        a.EmployeeId, DateTimeOffset.UtcNow, await time.GetTimeZoneAsync(ct), ct);
                var taskWeight = taskPerformance?.Score != null ? taskPerformance.Contribution : 0;
                var appraisalWeight = (100 - taskWeight) / 100m;
                var appraisalSubtotal = AppraisalScoring.Round(scored.Score.Total * appraisalWeight);
                a.TotalScore = taskPerformance?.Blend(scored.Score.Total) ?? scored.Score.Total;
                var contributions = await PersistOfficial(a, scored.Official, appraisalWeight, appraisalSubtotal, actor, ct);
                a.FinalFeedback = i.Comments; a.FinalizedBy = actor.UserId; a.ReleasedAt = null; a.HrReviewedAt = DateTimeOffset.UtcNow;
                await Snapshot(a, "FINAL", i, actor, new
                {
                    total = a.TotalScore,
                    originalAppraisalScore = scored.Score.Total,
                    appraisalSubtotal,
                    taskContribution = a.TotalScore - appraisalSubtotal,
                    taskPerformance,
                    contributions,
                    sections = scored.Score.Contributions,
                    inputs = SafeInputs(scored.Inputs),
                    managerFeedback = a.SupervisorComments,
                    finalFeedback = a.FinalFeedback,
                    templateVersionId = a.FormVersionId,
                    goalAgreementId = a.GoalAgreementId,
                    goals = (await AgreedGoals(a, ct)).Select(g => new { g.Id, g.Title, g.Direction, g.Unit, g.Target, g.Weight, g.SectionId, g.IsRequired, g.ParentVersionId, g.DueDate }),
                    criteria = await db.Set<AppraisalCriterion>().Where(c => c.FormVersionId == a.FormVersionId).Select(c => new { c.Id, c.CriterionName, c.MinScore, c.MaxScore, c.WeightPercentage, c.SectionId, c.IsRequired }).ToListAsync(ct),
                    policy = AppraisalScoring.Policy,
                    managerSubmittedBy = a.ManagerSubmittedBy
                }, ct);
                await SetState(a, "FINALIZED", actor, Reason(), ct); break;
            case "release-result":
                AppraisalAuthorization.Independent(actor, a, true);
                await ValidateFinalizer(a.AssignedHrEmployeeId, a.EmployeeId, a.SupervisorId, actor.CompanyId, ct);
                if (a.ReleasedAt.HasValue || !a.TotalScore.HasValue || !a.FinalizedBy.HasValue ||
                    !await db.Set<AppraisalReviewVersion>().AnyAsync(v => v.AppraisalId == a.Id && v.Revision == a.ReviewRevision && v.Kind == "FINAL", ct))
                    throw new AppraisalRuleException(Loc.T("Finalize the current review before releasing its result."));
                a.ReleasedAt = DateTimeOffset.UtcNow;
                await Snapshot(a, "RELEASE", i, actor, new { releasedAt = a.ReleasedAt }, ct);
                await SetState(a, "RELEASED", actor, "HR released the finalized result", ct); break;
            case "acknowledge":
                Demand("edit", "acknowledge", own);
                if (!a.ReleasedAt.HasValue) throw new AppraisalRuleException(Loc.T("Only the current released result can be acknowledged."));
                await Snapshot(a, "ACKNOWLEDGEMENT", i, actor, new { meaning = "I have read this result; acknowledgement does not indicate agreement.", comment = i.Comments }, ct);
                a.AcknowledgedAt = DateTimeOffset.UtcNow; await SetState(a, "ACKNOWLEDGED", actor, "Employee acknowledged reading the result", ct); break;
            case "return-self":
            case "return-manager":
                Demand("approve", "return", hr || (team && op == "return-self")); AppraisalAuthorization.Independent(actor, a);
                if (!(a.WorkflowState == "HR_REVIEW" && hr) && !(a.WorkflowState == "MANAGER_REVIEW" && team && op == "return-self")) throw new AppraisalRuleException(Loc.T("This review cannot be returned from its current stage."));
                var returnReason = Reason(); await AdvanceRevision(a, actor, ct);
                a.ManagerSubmittedBy = null; a.SupervisorSubmittedAt = null;
                if (op == "return-self") a.SelfSubmittedAt = null;
                await SetState(a, op == "return-self" ? "SELF_ASSESSMENT" : "MANAGER_REVIEW", actor, returnReason, ct, "RETURNED"); break;
            case "reopen":
                AppraisalAuthorization.Independent(actor, a, true);
                var reopenStage = i.ReopenFor switch
                {
                    null or "employee" => "SELF_ASSESSMENT",
                    "reviewer" => "MANAGER_REVIEW",
                    _ => throw new AppraisalRuleException(Loc.T("Choose whether to reopen for the employee or the reviewer."))
                };
                var reopenReason = Reason();
                await AdvanceRevision(a, actor, ct);
                if (reopenStage == "SELF_ASSESSMENT") a.SelfSubmittedAt = null;
                a.SupervisorSubmittedAt = null;
                a.ManagerSubmittedBy = null;
                a.ReleasedAt = null;
                a.TotalScore = null;
                a.FinalFeedback = null;
                a.FinalizedBy = null;
                a.HrReviewedAt = null;
                await SetState(a, reopenStage, actor, reopenReason, ct, "RETURNED");
                break;
            case "change-goals":
                AppraisalAuthorization.Independent(actor, a, true);
                var changeReason = Reason();
                await AdvanceRevision(a, actor, ct);
                a.SelfSubmittedAt = null;
                a.SupervisorSubmittedAt = null;
                a.ManagerSubmittedBy = null;
                await NewAgreement(a, actor, ct);
                await SetState(a, "GOAL_DRAFT", actor, changeReason, ct, "RETURNED");
                break;
            case "reassign":
                Demand("edit", "reassign", hr || setup);
                if (a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" or "CANCELLED") throw new AppraisalRuleException(Loc.T("A finalized or cancelled appraisal cannot be reassigned."));
                if (i.ReviewerId == a.SupervisorId) throw new AppraisalRuleException(Loc.T("Choose a different reviewer."));
                if(i.ReviewerId==a.AssignedHrEmployeeId)throw new AppraisalRuleException(Loc.T("Reviewer must differ from the assigned HR finalizer."));
                await Reviewer(i.ReviewerId, a.EmployeeId, actor.CompanyId, ct); var previous = a.SupervisorId; a.SupervisorId = i.ReviewerId;
                var reassignmentReason = Reason();
                var previousHadAction = a.WorkflowState is "GOALS_PENDING" or "MANAGER_REVIEW";
                if (a.WorkflowState == "HR_REVIEW") { await AdvanceRevision(a, actor, ct); a.ManagerSubmittedBy = null; a.SupervisorSubmittedAt = null; await SetState(a, "MANAGER_REVIEW", actor, reassignmentReason, ct, "REASSIGNED"); }
                else { await AdvanceRevision(a, actor, ct); Stamp(a, actor); db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(Appraisal), EntityId = a.Id, State = $"{a.ReviewRevision}:{a.WorkflowState}" + (a.WorkflowState is "GOALS_PENDING" or "MANAGER_REVIEW" ? ":REASSIGNED" : ""), CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow }); }
                if (previousHadAction)
                    QueueAssignmentNotice(a, "reviewer", previous, previous: true);
                if (a.WorkflowState is not ("GOALS_PENDING" or "MANAGER_REVIEW"))
                    QueueAssignmentNotice(a, "reviewer", a.SupervisorId, previous: false);
                Audit("Appraisal", a.Id, "Reviewer reassignment", actor, new { reviewerId = previous }, new { reviewerId = a.SupervisorId, reason = reassignmentReason }); break;
            case "cancel":
                Demand("edit", "cancel", hr || setup); AppraisalAuthorization.Independent(actor, a);
                if (a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" or "CANCELLED") throw new AppraisalRuleException(Loc.T("Finalized, acknowledged and cancelled appraisals cannot be cancelled."));
                await SetState(a, "CANCELLED", actor, Reason(), ct); break;
            case "private-note":
                Demand("edit", "private_notes", hr); if (a.WorkflowState is "FINALIZED" or "RELEASED" or "ACKNOWLEDGED" or "CANCELLED") throw new AppraisalRuleException(Loc.T("Reopen the review before editing private notes."));
                AppraisalAuthorization.Independent(actor, a); a.HrComments = i.Comments; Stamp(a, actor); Audit("Appraisal", a.Id, "Update private HR note", actor, after: new { privateNoteChanged = true, revision = a.ReviewRevision }); break;
            default: throw new AppraisalRuleException(Loc.T("Unknown appraisal action."));
        }
        return a.Id;
    }
}
