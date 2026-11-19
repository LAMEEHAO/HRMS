using System.Text.Json;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class InterviewValidationException(IReadOnlyList<(string Field, string Message)> errors)
    : EmployeeRuleException(Loc.T("Review the highlighted fields."))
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
            && !db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "CANCELLED" || r.ValueCode == "NO_SHOW" || r.ValueCode == "PENDING_SLOT_SELECTION"))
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
            ?? throw new EmployeeRuleException(Loc.T("Interview is unavailable."));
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
            throw new EmployeeRuleException(Loc.T("Enter a reason of 5–2000 characters."));
    }

    public Task<long> SaveInterviewTemplateAsync(InterviewTemplateInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync(input.Id.HasValue ? "edit" : "create", ct, RecruitmentModuleSlugs.InterviewTemplatesSetup);
        await security.RequireAsync("approve", ct, RecruitmentModuleSlugs.InterviewTemplatesSetup);
        if((await security.AccessAsync(RecruitmentModuleSlugs.InterviewTemplatesSetup,ct)).DataScope is not ("COMPANY" or "ORGANIZATION"))throw new EmployeeRuleException(Loc.T("Company recruitment tools access is required."));
        var errors = InterviewScorecards.ValidateTemplate(input).ToList();
        if (errors.Count > 0) throw new InterviewValidationException(errors);
        if (input.PositionId.HasValue) await PositionAsync(input.PositionId.Value, ct);
        if (input.VacancyId.HasValue && !await db.Set<JobVacancy>().AnyAsync(v => v.Id == input.VacancyId && v.CompanyId == Company && v.DeletedAt == null
            && (!input.PositionId.HasValue || v.PositionId == input.PositionId), ct)) throw new EmployeeRuleException(Loc.T("Choose a vacancy for this company and position."));
        var template = input.Id.HasValue ? await db.Set<InterviewScorecardTemplate>().SingleOrDefaultAsync(t => t.Id == input.Id && t.CompanyId == Company && t.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Template is unavailable.")) : new InterviewScorecardTemplate { CompanyId = Company };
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
            if (interview.ScorecardTemplateId != input.ScorecardTemplateId) throw new EmployeeRuleException(Loc.T("This round's scorecard is already fixed. Use a new round for different criteria."));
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
                ?? throw new EmployeeRuleException(Loc.T("Choose an active template matching this vacancy, position and round."));
            criteria = InterviewScorecards.Read<InterviewCriterion>(template.CriteriaJson);
            interview.ScorecardTemplateId = template.Id;
        }
        else criteria = InterviewScorecards.DefaultCriteria();
        interview.CriteriaJson = JsonSerializer.Serialize(criteria);
    }

    public Task<bool> SaveInterviewScorecardAsync(InterviewScorecardInput input, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.InterviewAccessAsync(ct);
        var employee = await security.EmployeeIdAsync(ct) ?? throw new EmployeeRuleException(Loc.T("A linked employee is required."));
        var interview = await WritableInterviewAsync(input.InterviewId, ct);
        if (!await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == interview.Id && p.DeletedAt == null && p.WaivedAt == null && p.InterviewerEmployeeId == employee, ct))
            throw new EmployeeRuleException(Loc.T("This interview is not assigned to you for evaluation."));
        Version(interview, input.InterviewVersion);
        if (interview.FeedbackLockedAt != null || interview.OnHoldAt != null || interview.ScheduledStart > Now
            || await CodeAsync(interview.StatusId, ct) is "CANCELLED" or "NO_SHOW" or "PENDING_SLOT_SELECTION") throw new EmployeeRuleException(Loc.T("Evaluation is not open for this interview."));
        var feedback = await db.Set<InterviewFeedback>().SingleOrDefaultAsync(f => f.InterviewId == interview.Id && f.InterviewerEmployeeId == employee && f.DeletedAt == null, ct);
        if (feedback?.SubmittedAt != null) throw new EmployeeRuleException(Loc.T("Your final evaluation is locked. Ask an authorised coordinator to reopen it with a reason."));
        if (feedback != null) Version(feedback, input.RowVersion);
        else if (!string.IsNullOrEmpty(input.RowVersion)) throw new EmployeeRuleException(Loc.T("Reload your scorecard before saving."));
        if (interview.CriteriaJson == null)
        {
            if (await db.Set<InterviewFeedback>().AnyAsync(f => f.InterviewId == interview.Id && f.DeletedAt == null && f.SubmittedAt != null, ct))
                throw new EmployeeRuleException(Loc.T("This is a historical overall-score round. Complete its legacy evaluation from the legacy action."));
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
        if (input.Submit && await AllInterviewEvaluationsResolvedAsync(interview.Id, ct))
        {
            var activePanelCount = await db.Set<ApplicationInterviewer>().CountAsync(p => p.InterviewId == interview.Id && p.DeletedAt == null && p.WaivedAt == null, ct);
            if (activePanelCount <= 1)
            {
                interview.EvaluationsReleasedAt ??= Now;
                interview.EvaluationsReleasedBy ??= Actor;
                var currentStatus = await CodeAsync(interview.StatusId, ct);
                if (currentStatus is "SCHEDULED" or "RESCHEDULED" && interview.ScheduledStart <= Now)
                {
                    interview.StatusId = await lifecycle.ReferenceAsync("INTERVIEW_STATUS", "COMPLETED", ct);
                    interview.OutcomeId ??= await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "INTERVIEW_OUTCOME" && r.ValueCode == "COMPLETED" && r.DeletedAt == null).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
                    interview.DecisionDueDate ??= RecruitmentRules.DecisionDue(await TodayAsync(ct), settings == null ? 3 : await settings.NumberAsync(Company, "RECRUITMENT_DECISION_DAYS", 3, 1, 30, ct));
                }
                Stamp(interview, false);
                await db.SaveChangesAsync(ct);
            }
            if (messaging != null)
            {
                var app = await ApplicationAsync(interview.ApplicationId, ct);
                await messaging.RecruiterNoticeAsync(Company, app, "INTERVIEW_EVALUATIONS_READY", $"evaluations:{interview.Id}:{feedback.Id}:{feedback.Revision}",
                    "All required interview evaluations are submitted and ready for hiring decision in HRMS.", ct);
            }
        }
        return true;
    }, ct);

    public Task<bool> ManageInterviewEvaluationAsync(long id, string? version, string action, long? employeeId, string? reason, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireInterviewCoordinatorAsync(ct);
        var interview = await WritableInterviewAsync(id, ct); Version(interview, version);
        if (interview.FeedbackLockedAt != null) throw new EmployeeRuleException(Loc.T("This round has a final decision and is locked."));
        var currentEmployee = await security.EmployeeIdAsync(ct);
        var ownPending = await BlindInterviewAsync(interview.ApplicationId, ct);
        if (ownPending.HasValue) throw new EmployeeRuleException(Loc.T("Complete your independent evaluation before coordinating this candidate's review."));
        switch (action)
        {
            case "release":
                if (!await AllInterviewEvaluationsResolvedAsync(id, ct)) throw new EmployeeRuleException(Loc.T("Resolve every active panel evaluation before releasing this round."));
                if (interview.EvaluationsReleasedAt.HasValue) throw new EmployeeRuleException(Loc.T("This round is already released."));
                interview.EvaluationsReleasedAt = Now; interview.EvaluationsReleasedBy = Actor;
                InterviewEvent(interview, "RELEASED", "Submitted panel evaluations released for discussion.");
                break;
            case "complete":
                if (interview.ScheduledStart > Now) throw new EmployeeRuleException(Loc.T("An interview cannot be marked completed before its scheduled start time."));
                var currentStatus = await CodeAsync(interview.StatusId, ct);
                if (currentStatus is not ("SCHEDULED" or "RESCHEDULED")) throw new EmployeeRuleException(Loc.T("Only a scheduled or rescheduled interview round can be marked completed."));
                interview.StatusId = await lifecycle.ReferenceAsync("INTERVIEW_STATUS", "COMPLETED", ct);
                interview.OutcomeId ??= await db.ReferenceValues.Where(r => r.ReferenceType.TypeCode == "INTERVIEW_OUTCOME" && r.ValueCode == "COMPLETED" && r.DeletedAt == null).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
                interview.DecisionDueDate ??= RecruitmentRules.DecisionDue(await TodayAsync(ct), settings == null ? 3 : await settings.NumberAsync(Company, "RECRUITMENT_DECISION_DAYS", 3, 1, 30, ct));
                InterviewEvent(interview, "COMPLETED", string.IsNullOrWhiteSpace(reason) ? "Interview round marked completed by coordinator." : reason.Trim());
                break;
            case "reopen":
                InterviewReason(reason);
                if (employeeId == currentEmployee) throw new EmployeeRuleException(Loc.T("Another authorised coordinator must reopen your own evaluation."));
                var feedback = await db.Set<InterviewFeedback>().SingleOrDefaultAsync(f => f.InterviewId == id && f.InterviewerEmployeeId == employeeId && f.DeletedAt == null && f.SubmittedAt != null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("Choose a submitted evaluation."));
                if (!await db.Set<ApplicationInterviewer>().AnyAsync(p => p.InterviewId == id && p.InterviewerEmployeeId == employeeId && p.DeletedAt == null && p.WaivedAt == null, ct))
                    throw new EmployeeRuleException(Loc.T("Restore the panel assignment before reopening its evaluation."));
                db.Add(new InterviewFeedbackRevision { FeedbackId = feedback.Id, Revision = feedback.Revision,
                    SubmissionCiphertext = protector.Encrypt(JsonSerializer.Serialize(feedback))!, Reason = reason!.Trim(), CreatedAt = Now, CreatedBy = Actor });
                feedback.Revision++; feedback.SubmittedAt = null; Stamp(feedback, false);
                interview.EvaluationsReleasedAt = null; interview.EvaluationsReleasedBy = null;
                InterviewEvent(interview, "EVALUATION_REOPENED", reason!.Trim());
                break;
            case "waive":
            case "restore-evaluation":
                InterviewReason(reason);
                if (employeeId == currentEmployee) throw new EmployeeRuleException(Loc.T("Another authorised coordinator must change your evaluation requirement."));
                var assignment = await db.Set<ApplicationInterviewer>().SingleOrDefaultAsync(p => p.InterviewId == id && p.InterviewerEmployeeId == employeeId && p.DeletedAt == null, ct)
                    ?? throw new EmployeeRuleException(Loc.T("Choose an active panel member."));
                if (action == "waive" && assignment.WaivedAt != null || action == "restore-evaluation" && assignment.WaivedAt == null) throw new EmployeeRuleException(Loc.T("This requirement already has that state."));
                assignment.WaivedAt = action == "waive" ? Now : null; assignment.WaivedBy = action == "waive" ? Actor : null; assignment.WaiverReason = reason!.Trim(); Stamp(assignment, false);
                interview.EvaluationsReleasedAt = null; interview.EvaluationsReleasedBy = null;
                InterviewEvent(interview, action == "waive" ? "EVALUATION_WAIVED" : "EVALUATION_RESTORED", reason.Trim());
                break;
            default: throw new EmployeeRuleException(Loc.T("Choose a valid evaluation action."));
        }
        Stamp(interview, false); return true;
    }, ct);

    public async Task<List<InterviewerAvailability>> GetInterviewerAvailabilitiesAsync(long employeeId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        return await db.Set<InterviewerAvailability>().AsNoTracking()
            .Where(a => a.CompanyId == Company && a.EmployeeId == employeeId && a.DeletedAt == null
                && (a.IsRecurring || (a.Date >= fromDate && a.Date <= toDate)))
            .OrderBy(a => a.Date).ThenBy(a => a.StartTime).ToListAsync(ct);
    }

    public async Task<long> SaveInterviewerAvailabilityAsync(InterviewerAvailabilityInput input, CancellationToken ct)
    {
        var employee = await security!.EmployeeIdAsync(ct) ?? throw new EmployeeRuleException(Loc.T("You must be an employee in this company to declare interview availability."));
        var duration = input.SlotDurationMinutes <= 0 ? 30 : input.SlotDurationMinutes;
        if (!InterviewerAvailability.AllowedSlotDurations.Contains(duration))
            throw new EmployeeRuleException(Loc.T("Choose a valid slot duration (15, 30, 45, 60, 90, or 120 minutes)."));
        if (input.EndTime <= input.StartTime)
            throw new EmployeeRuleException(Loc.T("End time must be after start time."));
        if ((input.EndTime - input.StartTime).TotalMinutes < duration)
            throw new EmployeeRuleException(Loc.T("The availability window must be at least {0} minutes long to fit one interview slot.", duration));
        if (!input.IsRecurring && input.Date < await TodayAsync(ct))
            throw new EmployeeRuleException(Loc.T("Cannot set availability in the past."));
        
        var record = input.Id.HasValue
            ? await db.Set<InterviewerAvailability>().SingleOrDefaultAsync(a => a.Id == input.Id && a.CompanyId == Company && a.EmployeeId == employee && a.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Availability slot is unavailable."))
            : new InterviewerAvailability { CompanyId = Company, EmployeeId = employee, UserId = Actor };
        
        record.Date = input.Date;
        record.StartTime = input.StartTime;
        record.EndTime = input.EndTime;
        record.SlotDurationMinutes = duration;
        record.IsRecurring = input.IsRecurring;
        record.DayOfWeek = input.IsRecurring ? (input.DayOfWeek ?? (input.Date.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)input.Date.DayOfWeek)) : null;
        Stamp(record, !input.Id.HasValue);
        if (!input.Id.HasValue) db.Add(record);
        await db.SaveChangesAsync(ct);
        return record.Id;
    }

    public async Task DeleteInterviewerAvailabilityAsync(long availabilityId, CancellationToken ct)
    {
        var employee = await security!.EmployeeIdAsync(ct) ?? throw new EmployeeRuleException(Loc.T("You must be an employee in this company."));
        var record = await db.Set<InterviewerAvailability>().SingleOrDefaultAsync(a => a.Id == availabilityId && a.CompanyId == Company && a.EmployeeId == employee && a.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Availability block is unavailable."));
        
        var zone = await companyTime!.GetTimeZoneAsync(ct);
        var nowUtc = DateTimeOffset.UtcNow;

        bool hasBookedCandidate;
        if (!record.IsRecurring)
        {
            var winStart = record.Date.ToDateTime(record.StartTime);
            var winEnd = record.Date.ToDateTime(record.EndTime);
            var startOffset = new DateTimeOffset(winStart, zone.GetUtcOffset(winStart)).ToUniversalTime();
            var endOffset = new DateTimeOffset(winEnd, zone.GetUtcOffset(winEnd)).ToUniversalTime();

            hasBookedCandidate = await (from i in db.Set<ApplicationInterview>().AsNoTracking()
                                        join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                                        where i.DeletedAt == null && i.ArchivedAt == null && a.DeletedAt == null && a.ArchivedAt == null && a.AppliedCompanyId == Company
                                        && (i.InterviewerEmployeeId == employee || db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.InterviewerEmployeeId == employee && p.DeletedAt == null))
                                        && db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "SCHEDULED" || r.ValueCode == "RESCHEDULED"))
                                        && i.ScheduledStart < endOffset && i.ScheduledEnd > startOffset
                                        select i.Id).AnyAsync(ct);
        }
        else
        {
            var upcomingBooked = await (from i in db.Set<ApplicationInterview>().AsNoTracking()
                                        join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                                        where i.DeletedAt == null && i.ArchivedAt == null && a.DeletedAt == null && a.ArchivedAt == null && a.AppliedCompanyId == Company
                                        && i.ScheduledEnd > nowUtc
                                        && (i.InterviewerEmployeeId == employee || db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == i.Id && p.InterviewerEmployeeId == employee && p.DeletedAt == null))
                                        && db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "SCHEDULED" || r.ValueCode == "RESCHEDULED"))
                                        select new { i.ScheduledStart, i.ScheduledEnd }).ToListAsync(ct);

            var targetDayOfWeek = record.DayOfWeek ?? (record.Date.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)record.Date.DayOfWeek);
            hasBookedCandidate = upcomingBooked.Any(i =>
            {
                var localStart = TimeZoneInfo.ConvertTime(i.ScheduledStart, zone);
                var localEnd = TimeZoneInfo.ConvertTime(i.ScheduledEnd, zone);
                var dayIso = localStart.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)localStart.DayOfWeek;
                if (dayIso != targetDayOfWeek) return false;
                var startT = TimeOnly.FromTimeSpan(localStart.TimeOfDay);
                var endT = TimeOnly.FromTimeSpan(localEnd.TimeOfDay);
                return startT < record.EndTime && endT > record.StartTime;
            });
        }

        if (hasBookedCandidate)
            throw new EmployeeRuleException(Loc.T("Cannot delete availability that contains a booked interview. Cancel or reschedule the candidate interview first."));

        record.DeletedAt = Now;
        Stamp(record, false);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<InterviewerSlotView>> GetInterviewerSlotsAsync(long employeeId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var zone = await companyTime!.GetTimeZoneAsync(ct);
        var nowUtc = DateTimeOffset.UtcNow;

        var availabilities = await db.Set<InterviewerAvailability>().AsNoTracking()
            .Where(a => a.CompanyId == Company && a.EmployeeId == employeeId && a.DeletedAt == null
                && (a.IsRecurring || (a.Date >= fromDate && a.Date <= toDate)))
            .ToListAsync(ct);

        var rangeStartLocal = fromDate.ToDateTime(TimeOnly.MinValue);
        var rangeEndLocal = toDate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var rangeStartUtc = new DateTimeOffset(rangeStartLocal, zone.GetUtcOffset(rangeStartLocal)).ToUniversalTime();
        var rangeEndUtc = new DateTimeOffset(rangeEndLocal, zone.GetUtcOffset(rangeEndLocal)).ToUniversalTime();

        var interviews = await (from i in db.Set<ApplicationInterview>().AsNoTracking()
                                join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                                join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId
                                join v in db.Set<JobVacancy>().AsNoTracking() on a.VacancyId equals v.Id
                                where i.DeletedAt == null && i.ArchivedAt == null
                                && a.DeletedAt == null && a.ArchivedAt == null && a.AppliedCompanyId == Company
                                && p.DeletedAt == null && v.DeletedAt == null
                                && i.ScheduledStart < rangeEndUtc && i.ScheduledEnd > rangeStartUtc
                                && (i.InterviewerEmployeeId == employeeId || db.Set<ApplicationInterviewer>().Any(pm => pm.InterviewId == i.Id && pm.InterviewerEmployeeId == employeeId && pm.DeletedAt == null))
                                && !db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "CANCELLED" || r.ValueCode == "NO_SHOW" || r.ValueCode == "PENDING_SLOT_SELECTION"))
                                select new
                                {
                                    i.Id,
                                    i.RoundNo,
                                    i.ScheduledStart,
                                    i.ScheduledEnd,
                                    i.StatusId,
                                    StatusCode = db.ReferenceValues.Where(r => r.Id == i.StatusId).Select(r => r.ValueCode).FirstOrDefault() ?? "",
                                    CandidateName = p.FullName,
                                    VacancyTitle = v.Title
                                }).ToListAsync(ct);

        var slots = new List<InterviewerSlotView>();
        var addedInterviewIds = new HashSet<long>();

        for (var day = fromDate; day <= toDate; day = day.AddDays(1))
        {
            var dayOfWeekIso = day.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
            var dayWindows = availabilities.Where(a => (!a.IsRecurring && a.Date == day) || (a.IsRecurring && a.DayOfWeek == dayOfWeekIso)).ToList();

            foreach (var win in dayWindows)
            {
                var duration = win.SlotDurationMinutes > 0 ? win.SlotDurationMinutes : 30;
                var cur = win.StartTime;
                while (cur.AddMinutes(duration) <= win.EndTime && cur < win.EndTime)
                {
                    var slotStart = cur;
                    var slotEnd = cur.AddMinutes(duration);
                    cur = slotEnd;

                    var localDt = day.ToDateTime(slotStart);
                    var slotStartOffset = new DateTimeOffset(localDt, zone.GetUtcOffset(localDt)).ToUniversalTime();
                    var slotEndOffset = slotStartOffset.AddMinutes(duration);

                    var matchedInterview = interviews.FirstOrDefault(i => i.ScheduledStart < slotEndOffset && i.ScheduledEnd > slotStartOffset);
                    if (matchedInterview != null)
                    {
                        // Render each booked interview once using its actual scheduled start/end time,
                        // preventing a 60-minute interview over 30-minute availability from counting twice.
                        if (addedInterviewIds.Add(matchedInterview.Id))
                        {
                            var localStart = TimeZoneInfo.ConvertTime(matchedInterview.ScheduledStart, zone);
                            var localEnd = TimeZoneInfo.ConvertTime(matchedInterview.ScheduledEnd, zone);
                            slots.Add(new InterviewerSlotView
                            {
                                AvailabilityId = win.Id,
                                Date = DateOnly.FromDateTime(localStart.Date),
                                StartTime = TimeOnly.FromTimeSpan(localStart.TimeOfDay),
                                EndTime = TimeOnly.FromTimeSpan(localEnd.TimeOfDay),
                                StartTimeOffset = localStart,
                                EndTimeOffset = localEnd,
                                IsBooked = true,
                                IsPast = matchedInterview.ScheduledEnd < nowUtc,
                                InterviewId = matchedInterview.Id,
                                CandidateName = matchedInterview.CandidateName,
                                VacancyTitle = matchedInterview.VacancyTitle,
                                RoundNo = matchedInterview.RoundNo,
                                StatusCode = matchedInterview.StatusCode
                            });
                        }
                        continue;
                    }

                    // Avoid duplicate unbooked slot if two windows overlap on the same start time
                    if (slots.Any(s => !s.IsBooked && s.Date == day && s.StartTime == slotStart)) continue;

                    var isPast = slotEndOffset < nowUtc;
                    slots.Add(new InterviewerSlotView
                    {
                        AvailabilityId = win.Id,
                        Date = day,
                        StartTime = slotStart,
                        EndTime = slotEnd,
                        StartTimeOffset = TimeZoneInfo.ConvertTime(slotStartOffset, zone),
                        EndTimeOffset = TimeZoneInfo.ConvertTime(slotEndOffset, zone),
                        IsBooked = false,
                        IsPast = isPast
                    });
                }
            }
        }

        foreach (var ui in interviews.Where(i => !addedInterviewIds.Contains(i.Id)))
        {
            var localStart = TimeZoneInfo.ConvertTime(ui.ScheduledStart, zone);
            var localEnd = TimeZoneInfo.ConvertTime(ui.ScheduledEnd, zone);
            var day = DateOnly.FromDateTime(localStart.Date);
            if (day >= fromDate && day <= toDate)
            {
                slots.Add(new InterviewerSlotView
                {
                    AvailabilityId = 0,
                    Date = day,
                    StartTime = TimeOnly.FromTimeSpan(localStart.TimeOfDay),
                    EndTime = TimeOnly.FromTimeSpan(localEnd.TimeOfDay),
                    StartTimeOffset = localStart,
                    EndTimeOffset = localEnd,
                    IsBooked = true,
                    IsPast = ui.ScheduledEnd < nowUtc,
                    InterviewId = ui.Id,
                    CandidateName = ui.CandidateName,
                    VacancyTitle = ui.VacancyTitle,
                    RoundNo = ui.RoundNo,
                    StatusCode = ui.StatusCode
                });
            }
        }

        return slots.OrderBy(s => s.Date).ThenBy(s => s.StartTime).ToList();
    }

    public async Task<MonthlyCalendarView> GetInterviewerMonthlyCalendarAsync(long employeeId, int year, int month, CancellationToken ct)
    {
        var zone = await companyTime!.GetTimeZoneAsync(ct);
        var nowUtc = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).Date);

        if (year < 2000 || year > 2100) year = today.Year;
        if (month < 1 || month > 12) month = today.Month;

        var firstDay = new DateOnly(year, month, 1);
        var lastDay = firstDay.AddMonths(1).AddDays(-1);

        var firstDayOfWeekIso = firstDay.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)firstDay.DayOfWeek;
        var startDate = firstDay.AddDays(1 - firstDayOfWeekIso);

        var lastDayOfWeekIso = lastDay.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)lastDay.DayOfWeek;
        var endDate = lastDay.AddDays(7 - lastDayOfWeekIso);

        var allSlots = await GetInterviewerSlotsAsync(employeeId, startDate, endDate, ct);
        var slotsByDay = allSlots.GroupBy(s => s.Date).ToDictionary(g => g.Key, g => g.OrderBy(s => s.StartTime).ToList());

        var days = new List<CalendarDayCell>();
        for (var day = startDate; day <= endDate; day = day.AddDays(1))
        {
            var daySlots = slotsByDay.GetValueOrDefault(day) ?? [];
            var openSlots = daySlots.Count(s => !s.IsBooked && !s.IsPast);
            var bookedInterviews = daySlots.Where(s => s.IsBooked).Select(s => s.InterviewId).Distinct().Count();

            days.Add(new CalendarDayCell
            {
                Date = day,
                IsCurrentMonth = day.Month == month && day.Year == year,
                IsToday = day == today,
                OpenSlotsCount = openSlots,
                BookedInterviewsCount = bookedInterviews,
                Slots = daySlots
            });
        }

        var prevMonthDate = firstDay.AddMonths(-1);
        var nextMonthDate = firstDay.AddMonths(1);

        return new MonthlyCalendarView
        {
            Year = year,
            Month = month,
            MonthName = firstDay.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
            PrevYear = prevMonthDate.Year,
            PrevMonth = prevMonthDate.Month,
            NextYear = nextMonthDate.Year,
            NextMonth = nextMonthDate.Month,
            Days = days
        };
    }

    public async Task<(int UpcomingCount, int OpenSlotsCount, int PendingEvaluationsCount)> GetInterviewerStatsAsync(long employeeId, CancellationToken ct)
    {
        var zone = await companyTime!.GetTimeZoneAsync(ct);
        var nowUtc = DateTimeOffset.UtcNow;
        var weekEndUtc = nowUtc.AddDays(7);

        var myInterviews = from i in db.Set<ApplicationInterview>().AsNoTracking()
                           join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                           where i.DeletedAt == null && i.ArchivedAt == null
                           && a.DeletedAt == null && a.ArchivedAt == null && a.AppliedCompanyId == Company
                           && (i.InterviewerEmployeeId == employeeId || db.Set<ApplicationInterviewer>().Any(pm => pm.InterviewId == i.Id && pm.InterviewerEmployeeId == employeeId && pm.DeletedAt == null))
                           select i;

        var upcoming = await (from i in myInterviews
                              where i.ScheduledStart >= nowUtc && i.ScheduledStart <= weekEndUtc
                              && db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "SCHEDULED" || r.ValueCode == "RESCHEDULED"))
                              select i.Id).CountAsync(ct);

        var pendingEvaluations = await (from i in myInterviews
                                        where i.ScheduledStart <= nowUtc
                                        && i.FeedbackLockedAt == null && i.OnHoldAt == null
                                        && !db.ReferenceValues.Any(r => r.Id == i.StatusId && (r.ValueCode == "CANCELLED" || r.ValueCode == "NO_SHOW" || r.ValueCode == "PENDING_SLOT_SELECTION"))
                                        && (db.Set<ApplicationInterviewer>().Any(pm => pm.InterviewId == i.Id && pm.InterviewerEmployeeId == employeeId && pm.DeletedAt == null && pm.WaivedAt == null)
                                            || (!db.Set<ApplicationInterviewer>().Any(pm => pm.InterviewId == i.Id && pm.DeletedAt == null) && i.InterviewerEmployeeId == employeeId))
                                        && !db.Set<InterviewFeedback>().Any(f => f.InterviewId == i.Id && f.InterviewerEmployeeId == employeeId && f.SubmittedAt != null && f.DeletedAt == null)
                                        select i.Id).CountAsync(ct);

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime);
        var slots = await GetInterviewerSlotsAsync(employeeId, today, today.AddDays(14), ct);
        var openSlots = slots.Count(s => !s.IsBooked && !s.IsPast);

        return (upcoming, openSlots, pendingEvaluations);
    }

    public async Task<int> GetNextValidRoundAsync(long applicationId, CancellationToken ct)
    {
        var interviews = await (from i in db.Set<ApplicationInterview>().AsNoTracking()
                                join r in db.ReferenceValues.AsNoTracking() on i.StatusId equals r.Id into rs
                                from r in rs.DefaultIfEmpty()
                                where i.ApplicationId == applicationId && i.DeletedAt == null
                                orderby i.RoundNo descending, i.Id descending
                                select new
                                {
                                    i.Id,
                                    i.RoundNo,
                                    StatusCode = r != null ? r.ValueCode : "",
                                    HasNextRoundDecision = db.Set<ApplicationDecision>().Any(d => d.InterviewId == i.Id && d.DeletedAt == null
                                        && db.ReferenceValues.Any(rv => rv.Id == d.DecisionId && rv.ValueCode == "NEXT_ROUND"))
                                }).ToListAsync(ct);

        if (interviews.Count == 0) return 1;
        var latest = interviews[0];
        // Situation 5: A cancelled appointment without a NEXT_ROUND exception decision stays on the same round number for replacement.
        if (latest.StatusCode == "CANCELLED" && !latest.HasNextRoundDecision)
            return Math.Max(1, latest.RoundNo);
        return Math.Max(1, latest.RoundNo + 1);
    }

    public Task CancelInterviewAsync(long interviewId, string reason, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var interview = await db.Set<ApplicationInterview>().SingleOrDefaultAsync(i => i.Id == interviewId && i.DeletedAt == null && i.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Interview is unavailable."));
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == interview.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Application is unavailable."));
        var oldStatus = await CodeAsync(interview.StatusId, ct);
        if (oldStatus is "CANCELLED" or "COMPLETED" or "NO_SHOW")
            throw new EmployeeRuleException(Loc.T("This interview is already finalized and cannot be cancelled."));
        InterviewReason(reason);
        interview.StatusId = await lifecycle.ReferenceAsync("INTERVIEW_STATUS", "CANCELLED", ct);
        interview.CancelledAt = Now;
        interview.CalendarSequence++;
        Stamp(interview, false);
        InterviewEvent(interview, "CANCELLED", reason);
        var interviewerIds = await db.Set<ApplicationInterviewer>().Where(p => p.InterviewId == interview.Id && p.DeletedAt == null && p.InterviewerEmployeeId.HasValue).Select(p => p.InterviewerEmployeeId!.Value).ToListAsync(ct);
        if (messaging != null)
        {
            await messaging.InterviewAsync(Company, app, interview, interviewerIds, ct);
        }
        return true;
    }, ct);

    public Task ResendInterviewBookingInvitationAsync(long interviewId, string bookingUrl, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var interview = await db.Set<ApplicationInterview>().SingleOrDefaultAsync(i => i.Id == interviewId && i.DeletedAt == null && i.ArchivedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Interview is unavailable."));
        var app = await db.Set<JobApplication>().SingleOrDefaultAsync(a => a.Id == interview.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException(Loc.T("Application is unavailable."));
        if (messaging != null)
        {
            await messaging.InterviewInvitationAsync(Company, app, interview, bookingUrl, ct);
        }
        return true;
    }, ct);
}

