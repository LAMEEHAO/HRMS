using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class InterviewValidationException(IReadOnlyList<(string Field, string Message)> errors)
    : EmployeeRuleException("Review the highlighted fields.")
{
    public IReadOnlyList<(string Field, string Message)> Errors { get; } = errors;
}

public sealed partial class RecruitmentService
{
    public async Task<long?> BlindInterviewAsync(long applicationId, CancellationToken ct)
    {
        var employee = await security!.EmployeeIdAsync(ct);
        if (!employee.HasValue) return null;
        return await db.Set<ApplicationInterview>().Where(i => i.ApplicationId == applicationId && i.DeletedAt == null && i.ArchivedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == i.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null)
            && !db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "CANCELLED" || r.ValueCode == "NO_SHOW"))
            && db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.DeletedAt == null && p.WaivedAt == null && p.InterviewerEmployeeId == employee)
            && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == i.Id && f.InterviewerEmployeeId == employee && f.DeletedAt == null && f.SubmittedAt != null))
            .OrderByDescending(i => i.RoundNo).Select(i => (long?)i.Id).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> CanReviewInterviewAsync(ApplicationInterview interview, CancellationToken ct)
    {
        if(!await db.Set<JobApplication>().AnyAsync(a=>a.Id==interview.ApplicationId&&a.AppliedCompanyId==Company&&a.DeletedAt==null,ct))return false;
        if (await BlindInterviewAsync(interview.ApplicationId, ct) != null) return false;
        var employee = await security!.EmployeeIdAsync(ct);
        var panel = employee.HasValue && await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == interview.Id
            && p.DeletedAt == null && p.InterviewerEmployeeId == employee, ct);
        // A panel member, including an HR approver, waits for the explicit release.
        if (panel) return interview.EvaluationsReleasedAt.HasValue && await AllInterviewEvaluationsResolvedAsync(interview.Id, ct);
        return await security.IsInterviewCoordinatorAsync(ct);
    }

    public async Task<bool> AllInterviewEvaluationsResolvedAsync(long interviewId, CancellationToken ct) =>
        await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == interviewId && p.DeletedAt == null, ct)
        && !await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == interviewId && p.DeletedAt == null && p.WaivedAt == null
            && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == interviewId && f.InterviewerEmployeeId == p.InterviewerEmployeeId
                && f.DeletedAt == null && f.SubmittedAt != null), ct);

    public async Task<List<InterviewFeedback>> VisibleInterviewFeedbackAsync(ApplicationInterview interview, CancellationToken ct)
    {
        if (!await CanReviewInterviewAsync(interview, ct)) return [];
        return await db.Set<InterviewFeedback>().AsNoTracking().Where(f => f.InterviewId == interview.Id && f.DeletedAt == null && f.SubmittedAt != null)
            .OrderBy(f => f.InterviewerEmployeeId).ToListAsync(ct);
    }

    private async Task<ApplicationInterview> WritableInterviewAsync(long id, CancellationToken ct)
    {
        var interview = await db.Set<ApplicationInterview>().SingleOrDefaultAsync(i => i.Id == id && i.DeletedAt == null && i.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException("Interview is unavailable.");
        await ApplicationAsync(interview.ApplicationId, ct);
        return interview;
    }
    private void InterviewEvent(ApplicationInterview interview, string action, string reason)
    {
        db.Add(new InterviewEvent { InterviewId = interview.Id, Action = action, Reason = reason, CreatedAt = Now, CreatedBy = Actor });
        audit.Record("Recruitment interview", AuditAction.Update, interview.Id, action, new { companyId = Company });
    }
    private static void InterviewReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 5 || reason.Length > 2000)
            throw new EmployeeRuleException("Enter a reason of 5–2000 characters.");
    }

    public Task<long> SaveInterviewTemplateAsync(InterviewTemplateInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync(input.Id.HasValue ? "edit" : "create", ct, RecruitmentModuleSlugs.Tools);
        await security.RequireAsync("approve", ct, RecruitmentModuleSlugs.Tools);
        if((await security.AccessAsync(RecruitmentModuleSlugs.Tools,ct)).DataScope is not ("COMPANY" or "ORGANIZATION"))throw new EmployeeRuleException("Company recruitment tools access is required.");
        var errors = InterviewScorecards.ValidateTemplate(input).ToList();
        if (errors.Count > 0) throw new InterviewValidationException(errors);
        if (input.PositionId.HasValue) await PositionAsync(input.PositionId.Value, ct);
        if (input.VacancyId.HasValue && !await db.Set<JobVacancy>().AnyAsync(v => v.Id == input.VacancyId && v.CompanyId == Company && v.DeletedAt == null
            && (!input.PositionId.HasValue || v.PositionId == input.PositionId), ct)) throw new EmployeeRuleException("Choose a vacancy for this company and position.");
        var template = input.Id.HasValue ? await db.Set<InterviewScorecardTemplate>().SingleOrDefaultAsync(t => t.Id == input.Id && t.CompanyId == Company && t.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Template is unavailable.") : new InterviewScorecardTemplate { CompanyId = Company };
        if (input.Id.HasValue) Version(template, input.RowVersion); else db.Add(template);
        template.Name = input.Name.Trim(); template.PositionId = input.PositionId; template.VacancyId = input.VacancyId;
        template.RoundNo = input.RoundNo; template.IsActive = input.IsActive; template.CriteriaJson = JsonSerializer.Serialize(input.Criteria);
        Stamp(template, !input.Id.HasValue); await db.SaveChangesAsync(ct);
        audit.Record("Interview template", input.Id.HasValue ? AuditAction.Update : AuditAction.Create, template.Id, "Scorecard template saved", new { companyId = Company });
        return template.Id;
    }, ct);

    private async Task SnapshotInterviewCriteriaAsync(ApplicationInterview interview, JobApplication app, RecruitmentInput input, CancellationToken ct)
    {
        if (interview.CriteriaJson != null)
        {
            if (interview.ScorecardTemplateId != input.ScorecardTemplateId) throw new EmployeeRuleException("This round's scorecard is already fixed. Use a new round for different criteria.");
            return;
        }
        // Never invent criterion ratings for a historical round with submitted feedback.
        if (input.Id.HasValue && await db.Set<InterviewFeedback>().AnyAsync(f => f.InterviewId == interview.Id && f.DeletedAt == null, ct)) return;
        List<InterviewCriterion> criteria;
        if (input.ScorecardTemplateId.HasValue)
        {
            var template = await db.Set<InterviewScorecardTemplate>().SingleOrDefaultAsync(t => t.Id == input.ScorecardTemplateId && t.CompanyId == Company
                && t.DeletedAt == null && t.IsActive && (t.PositionId == null || t.PositionId == app.AppliedPositionId)
                && (t.VacancyId == null || t.VacancyId == app.VacancyId) && (t.RoundNo == null || t.RoundNo == input.RoundNo), ct)
                ?? throw new EmployeeRuleException("Choose an active template matching this vacancy, position and round.");
            criteria = InterviewScorecards.Read<InterviewCriterion>(template.CriteriaJson);
            interview.ScorecardTemplateId = template.Id;
        }
        else criteria = InterviewScorecards.DefaultCriteria();
        interview.CriteriaJson = JsonSerializer.Serialize(criteria);
    }

    public Task<bool> SaveInterviewScorecardAsync(InterviewScorecardInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.InterviewAccessAsync(ct);
        var employee = await security.EmployeeIdAsync(ct) ?? throw new EmployeeRuleException("A linked employee is required.");
        var interview = await WritableInterviewAsync(input.InterviewId, ct);
        if (!await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == interview.Id && p.DeletedAt == null && p.WaivedAt == null && p.InterviewerEmployeeId == employee, ct))
            throw new EmployeeRuleException("This interview is not assigned to you for evaluation.");
        Version(interview, input.InterviewVersion);
        if (interview.FeedbackLockedAt != null || interview.OnHoldAt != null || interview.ScheduledStart > Now
            || await CodeAsync(interview.StatusId, ct) is "CANCELLED" or "NO_SHOW") throw new EmployeeRuleException("Evaluation is not open for this interview.");
        var feedback = await db.Set<InterviewFeedback>().SingleOrDefaultAsync(f => f.InterviewId == interview.Id && f.InterviewerEmployeeId == employee && f.DeletedAt == null, ct);
        if (feedback?.SubmittedAt != null) throw new EmployeeRuleException("Your final evaluation is locked. Ask an authorised coordinator to reopen it with a reason.");
        if (feedback != null) Version(feedback, input.RowVersion);
        else if (!string.IsNullOrEmpty(input.RowVersion)) throw new EmployeeRuleException("Reload your scorecard before saving.");
        if (interview.CriteriaJson == null)
        {
            if (await db.Set<InterviewFeedback>().AnyAsync(f => f.InterviewId == interview.Id && f.DeletedAt == null && f.SubmittedAt != null, ct))
                throw new EmployeeRuleException("This is a historical overall-score round. Complete its legacy evaluation from the legacy action.");
            interview.CriteriaJson = JsonSerializer.Serialize(InterviewScorecards.DefaultCriteria()); Stamp(interview, false);
        }
        var criteria = InterviewScorecards.Read<InterviewCriterion>(interview.CriteriaJson);
        var errors = InterviewScorecards.Validate(criteria, input).ToList();
        if (errors.Count > 0) throw new InterviewValidationException(errors);
        await OptionalReference(input.RecommendationId, "INTERVIEW_RECOMMENDATION", ct);
        var created = feedback == null;
        feedback ??= new InterviewFeedback { InterviewId = interview.Id, InterviewerEmployeeId = employee };
        if (created) db.Add(feedback);
        feedback.ScoresJson = JsonSerializer.Serialize(input.Ratings); feedback.WeightedScore = InterviewScorecards.Average(criteria, input.Ratings);
        feedback.RecommendationId = input.RecommendationId; feedback.Strengths = input.Strengths; feedback.Concerns = input.Concerns; feedback.Comments = input.Comments;
        feedback.SubmittedAt = input.Submit ? Now : null; Stamp(feedback, created);
        // Do not touch the round for each draft: independent interviewers use independent row versions.
        await db.SaveChangesAsync(ct);
        audit.Record("Interview scorecard", AuditAction.Update, feedback.Id, input.Submit ? "Final evaluation submitted" : "Private draft saved", new { companyId = Company, interview.Id });
        if (input.Submit && await AllInterviewEvaluationsResolvedAsync(interview.Id, ct) && messaging != null)
        {
            var app = await ApplicationAsync(interview.ApplicationId, ct);
            await messaging.RecruiterNoticeAsync(Company, app, "INTERVIEW_EVALUATIONS_READY", $"evaluations:{interview.Id}:{feedback.Id}:{feedback.Revision}",
                "All required interview evaluations are resolved. Review the submitted scorecards and release the round in HRMS.", ct);
        }
        return true;
    }, ct);

    public Task<bool> ManageInterviewEvaluationAsync(long id, string? version, string action, long? employeeId, string? reason, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireInterviewCoordinatorAsync(ct);
        var interview = await WritableInterviewAsync(id, ct); Version(interview, version);
        if (interview.FeedbackLockedAt != null) throw new EmployeeRuleException("This round has a final decision and is locked.");
        var currentEmployee = await security.EmployeeIdAsync(ct);
        var ownPending = await BlindInterviewAsync(interview.ApplicationId, ct);
        if (ownPending.HasValue) throw new EmployeeRuleException("Complete your independent evaluation before coordinating this candidate's review.");
        switch (action)
        {
            case "release":
                if (!await AllInterviewEvaluationsResolvedAsync(id, ct)) throw new EmployeeRuleException("Resolve every active panel evaluation before releasing this round.");
                if (interview.EvaluationsReleasedAt.HasValue) throw new EmployeeRuleException("This round is already released.");
                interview.EvaluationsReleasedAt = Now; interview.EvaluationsReleasedBy = Actor;
                InterviewEvent(interview, "RELEASED", "Submitted panel evaluations released for discussion.");
                break;
            case "reopen":
                InterviewReason(reason);
                if (employeeId == currentEmployee) throw new EmployeeRuleException("Another authorised coordinator must reopen your own evaluation.");
                var feedback = await db.Set<InterviewFeedback>().SingleOrDefaultAsync(f => f.InterviewId == id && f.InterviewerEmployeeId == employeeId && f.DeletedAt == null && f.SubmittedAt != null, ct)
                    ?? throw new EmployeeRuleException("Choose a submitted evaluation.");
                if (!await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == id && p.InterviewerEmployeeId == employeeId && p.DeletedAt == null && p.WaivedAt == null, ct))
                    throw new EmployeeRuleException("Restore the panel assignment before reopening its evaluation.");
                db.Add(new InterviewFeedbackRevision { FeedbackId = feedback.Id, Revision = feedback.Revision,
                    SubmissionCiphertext = protector.Encrypt(JsonSerializer.Serialize(feedback))!, Reason = reason!.Trim(), CreatedAt = Now, CreatedBy = Actor });
                feedback.Revision++; feedback.SubmittedAt = null; Stamp(feedback, false);
                interview.EvaluationsReleasedAt = null; interview.EvaluationsReleasedBy = null;
                InterviewEvent(interview, "EVALUATION_REOPENED", reason!.Trim());
                break;
            case "waive":
            case "restore-evaluation":
                InterviewReason(reason);
                if (employeeId == currentEmployee) throw new EmployeeRuleException("Another authorised coordinator must change your evaluation requirement.");
                var assignment = await db.Set<ApplicationInterviewer>().SingleOrDefaultAsync(p => p.InterviewId == id && p.InterviewerEmployeeId == employeeId && p.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException("Choose an active panel member.");
                if (action == "waive" && assignment.WaivedAt != null || action == "restore-evaluation" && assignment.WaivedAt == null) throw new EmployeeRuleException("This requirement already has that state.");
                assignment.WaivedAt = action == "waive" ? Now : null; assignment.WaivedBy = action == "waive" ? Actor : null; assignment.WaiverReason = reason!.Trim(); Stamp(assignment, false);
                interview.EvaluationsReleasedAt = null; interview.EvaluationsReleasedBy = null;
                InterviewEvent(interview, action == "waive" ? "EVALUATION_WAIVED" : "EVALUATION_RESTORED", reason.Trim());
                break;
            default: throw new EmployeeRuleException("Choose a valid evaluation action.");
        }
        Stamp(interview, false); return true;
    }, ct);
}
