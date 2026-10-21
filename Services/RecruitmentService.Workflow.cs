using System.ComponentModel.DataAnnotations;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class RecruitmentWorkflowInput
{
    public Guid CreationKey { get; set; } = Guid.NewGuid();
    public RequisitionVacancyInput Vacancy { get; set; } = new();
    public long? Id { get; set; }
    public string? RowVersion { get; set; }
    public long ApplicationId { get; set; }
    public long VacancyId { get; set; }
    public long PositionId { get; set; }
    public long DepartmentId { get; set; }
    [Range(1, 10000)] public int Headcount { get; set; } = 1;
    public long ReasonId { get; set; }
    [StringLength(2000)] public string? Notes { get; set; }
    public DateOnly? TargetDate { get; set; }
    public long? FirstApproverId { get; set; }
    public long? SecondApproverId { get; set; }
    [StringLength(2000)] public string? ApprovalComment { get; set; }
    public string Action { get; set; } = "save";
    [StringLength(2000)] public string? ReviewNotes { get; set; }
    public long? NewReviewerId { get; set; }
    [StringLength(2000)] public string? ReassignmentReason { get; set; }
    public long PlatformId { get; set; }
    [Url, StringLength(1000)] public string? Url { get; set; }
    public DateOnly PostedDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    [StringLength(200), Required] public string Name { get; set; } = "";
    [EmailAddress, StringLength(320)] public string? Email { get; set; }
    [StringLength(50), RegularExpression(@"^[0-9+()\- ]{6,50}$")] public string? MobileNo { get; set; }
    public long? SourceId { get; set; }
    public bool SendRejectionEmail { get; set; }
    [Range(1,5)] public int Score { get; set; } = 3;
    public long RecommendationId { get; set; }
    [StringLength(2000)] public string? Strengths { get; set; }
    [StringLength(2000)] public string? Concerns { get; set; }
    public long? AssignedUserId { get; set; }
}

public sealed partial class RecruitmentService
{
    public Task<bool> ResendOfferLinkAsync(long id,string? version,CancellationToken ct)=>lifecycle.TransactionAsync(async()=>
    {
        await security!.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);await security.RequireAsync("sensitive", ct, RecruitmentModuleSlugs.Offers);
        var offer=await db.Set<JobOffer>().SingleOrDefaultAsync(o=>o.Id==id&&o.DeletedAt==null&&db.Set<JobApplication>().Any(a=>a.Id==o.ApplicationId&&a.AppliedCompanyId==Company&&a.DeletedAt==null),ct)
            ??throw new EmployeeRuleException("Offer is unavailable.");
        Version(offer,version);var app=await ApplicationAsync(offer.ApplicationId,ct);
        if(app.ConvertedEmployeeId.HasValue)throw new EmployeeRuleException("This applicant is already an employee.");
        var status=await CodeAsync(offer.StatusId,ct);
        if(status is not ("SENT" or "ACCEPTED"))throw new EmployeeRuleException("Only sent or accepted offers have candidate links.");
        if(status=="SENT"&&offer.ExpiryDate<await TodayAsync(ct))throw new EmployeeRuleException("The offer has expired. Review its status before sending another link.");
        await messaging!.InviteAsync(Company,app,status=="SENT"?"OFFER":"PREHIRE",offer,ct);Stamp(offer,false);
        audit.Record("Recruitment offer",AuditAction.Update,offer.Id,"Candidate link reissued",new{companyId=Company,status});return true;
    },ct);
    public Task<bool> RetryEmailAsync(RecruitmentWorkflowInput i, CancellationToken ct, string module = RecruitmentModuleSlugs.RecruitmentEmailDelivery) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync("edit", ct, module);
        var mail = await db.Set<RecruitmentEmail>().SingleOrDefaultAsync(x => x.Id == i.Id && x.CompanyId == Company && x.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Message unavailable.");
        Version(mail, i.RowVersion);
        if (mail.Status != "FAILED") throw new EmployeeRuleException("Only failed messages can be retried manually.");
        mail.Status = "PENDING"; mail.Attempts = 0; mail.NextAttemptAt = Now; mail.LastError = null; Stamp(mail, false);
        audit.Record("Recruitment email", AuditAction.Update, mail.Id, "Failed message queued for retry", new { companyId = Company }); return true;
    }, ct);
    public Task<long> RequisitionAsync(RecruitmentWorkflowInput i, CancellationToken ct, string module = RecruitmentModuleSlugs.Requisitions) => lifecycle.TransactionAsync(async () =>
    {
        if (security == null) throw new EmployeeRuleException("Hiring request authorization is unavailable.");
        if (!await CombinedRequisitionReadyAsync(ct)) throw new EmployeeRuleException("The combined requisition update is pending administrator-approved database setup. Existing records are retained.");
        if (await HrReviewReadyAsync(ct) && (!i.Id.HasValue || await db.Set<RequisitionHrRoute>().AnyAsync(x => x.RequisitionId == i.Id && x.CompanyId == Company, ct)))
            return await HrReviewRequisitionAsync(i, ct, module);
        if (i.Action is not ("save" or "submit" or "approve" or "reject" or "cancel" or "salary" or "complete-vacancy"))
            throw new EmployeeRuleException("Choose a valid requisition action.");
        if(module is not (RecruitmentModuleSlugs.Canonical or RecruitmentModuleSlugs.Tools or RecruitmentModuleSlugs.Requisitions or "hiring-requests"))throw new EmployeeRuleException("Invalid request scope.");
        if(i.Action is "approve" or "reject")await security.RequireAsync("approve",ct,module);
        else await security.AccessAsync(module,ct); // Page access allows users to create and maintain only their own draft requisitions.
        var allowed = await security.DepartmentsAsync(ct, module);
        if (!i.Id.HasValue)
        {
            if (i.Action is not ("save" or "submit")) throw new EmployeeRuleException("Save the requisition before performing this action.");
            if (i.CreationKey == Guid.Empty) throw new EmployeeRuleException("Reload the new requisition form before saving.");
            var replay = await db.Set<RequisitionVacancyDraft>().AsNoTracking().SingleOrDefaultAsync(d => d.CompanyId == Company && d.CreatedBy == Actor && d.CreationKey == i.CreationKey, ct);
            if (replay != null) return replay.RequisitionId;
        }
        var r = i.Id.HasValue ? await db.Set<JobRequisition>().SingleOrDefaultAsync(x => x.Id == i.Id && x.CompanyId == Company && x.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Hiring request unavailable.") : new JobRequisition { CompanyId = Company,
                RequisitionNo = await lifecycle.NumberAsync("REQUISITION_NO", "REQ", ct),
                RequestedByEmployeeId = await security.EmployeeIdAsync(ct) };
        if (i.Id.HasValue) Version(r, i.RowVersion);
        var old = i.Id.HasValue ? await CodeAsync(r.StatusId, ct) : "DRAFT";
        if (r.ArchivedAt.HasValue) throw new EmployeeRuleException("Restore this requisition before making changes.");
        if (i.Action is "salary" or "complete-vacancy" && r.CreatedBy != Actor && r.FirstApproverId != Actor && r.SecondApproverId != Actor
            && !(r.DepartmentId.HasValue && allowed.Contains(r.DepartmentId.Value)))
            throw new EmployeeRuleException("Hiring request unavailable in your department scope.");
        RequisitionVacancyDraft? approvedDraft = null;
        if (i.Action is "approve" or "reject")
        {
            if (old != "SUBMITTED") throw new EmployeeRuleException("Only submitted requests can be decided.");
            var prior = await db.Set<JobRequisitionApproval>().Where(x => x.RequisitionId == r.Id && x.DeletedAt == null).ToListAsync(ct);
            var firstDecision = prior.SingleOrDefault(x => x.LevelNo == 1);
            var finalDecision = prior.SingleOrDefault(x => x.LevelNo == 2);
            int level;
            if (firstDecision == null)
            {
                if (Actor == r.SecondApproverId)
                    throw new EmployeeRuleException("The first approver must approve this request before the final approver can decide it.");
                level = 1;
            }
            else
            {
                if (firstDecision.Decision != "APPROVED")
                    throw new EmployeeRuleException("The first approval was not approved, so final approval is unavailable.");
                if (finalDecision != null)
                    throw new EmployeeRuleException("The final approval has already been recorded.");
                level = 2;
            }
            if (Actor != (level == 1 ? r.FirstApproverId : r.SecondApproverId) || r.CreatedBy == Actor)
                throw new EmployeeRuleException("Only the assigned approver can decide this level; self-approval is not allowed.");
            if (i.Action == "reject" && string.IsNullOrWhiteSpace(i.ApprovalComment)) throw new EmployeeRuleException("Enter a rejection reason.");
            if (i.Action == "approve" && level == 2)
            {
                approvedDraft = await db.Set<RequisitionVacancyDraft>().SingleOrDefaultAsync(d => d.RequisitionId == r.Id && d.CompanyId == Company, ct);
                if (approvedDraft != null)
                {
                    var details = ReadVacancyDraft(approvedDraft);
                    await ValidateRequisitionVacancyAsync(details, true, ct, r.PositionId);
                    if (!approvedDraft.SalaryCompletedAt.HasValue || !details.SalaryMinimum.HasValue || !details.SalaryMaximum.HasValue)
                        throw new EmployeeRuleException("Pending HR completion: authorised HR must complete the salary range before final approval.");
                }
            }
            db.Add(new JobRequisitionApproval { RequisitionId = r.Id, LevelNo = level, ApproverUserId = security.Actor,
                Decision = i.Action=="approve"?"APPROVED":"REJECTED", Comment = i.ApprovalComment, DecidedAt = Now, CreatedAt = Now, CreatedBy = Actor });
            if (i.Action == "reject" || level >= r.ApprovalLevels) r.StatusId = await RefAsync("REQUISITION_STATUS", i.Action == "reject" ? "REJECTED" : "APPROVED", ct);
        }
        else if (i.Action == "salary") await CompleteRequisitionSalaryAsync(r, i, old, ct);
        else if (i.Action == "complete-vacancy") await CompleteLegacyRequisitionVacancyAsync(r, i, old, ct);
        else if (i.Action == "cancel")
        {
            if (r.CreatedBy != Actor || old != "DRAFT") throw new EmployeeRuleException("Only your own draft request can be cancelled.");
            if (await db.Set<JobVacancy>().AnyAsync(v => v.RequisitionId == r.Id && v.DeletedAt == null, ct)) throw new EmployeeRuleException("This request already has a vacancy.");
            r.StatusId = await RefAsync("REQUISITION_STATUS", "CANCELLED", ct);
        }
        else
        {
            if (old != "DRAFT" || (i.Id.HasValue && r.CreatedBy != Actor)) throw new EmployeeRuleException("Only the requester can edit a draft.");
            var submit = i.Action == "submit";
            var p = i.PositionId > 0 ? await PositionAsync(i.PositionId, ct) : null;
            if (p != null && !allowed.Contains(p.DepartmentId)) throw new RecruitmentFieldRuleException("Input.PositionId", "Choose a position in your department scope.");
            if (submit && p == null) throw new RecruitmentFieldRuleException("Input.PositionId", "Select the requested position before submitting.");
            if (i.Headcount < 1 || i.Headcount > 10000) throw new RecruitmentFieldRuleException("Input.Headcount", "Headcount must be between 1 and 10,000.");
            if (submit && !i.TargetDate.HasValue) throw new RecruitmentFieldRuleException("Input.TargetDate", "Enter the target start date before submitting.");
            if (i.TargetDate.HasValue && i.TargetDate.Value.Year < 1900) throw new RecruitmentFieldRuleException("Input.TargetDate", "Enter a valid target start date.");
            if (i.Notes?.Length > 2000 || (submit && string.IsNullOrWhiteSpace(i.Notes))) throw new RecruitmentFieldRuleException("Input.Notes", "Enter a comment of at most 2,000 characters.");
            if (i.ReasonId > 0)
            {
                try { await ValidateRefAsync(i.ReasonId, "REQUISITION_REASON", ct); }
                catch (EmployeeRuleException) { throw new RecruitmentFieldRuleException("Input.ReasonId", "Choose a valid request reason."); }
            }
            else if (submit) throw new RecruitmentFieldRuleException("Input.ReasonId", "Select the request reason before submitting.");
            r.DepartmentId = p?.DepartmentId; r.PositionId = p?.Id; r.Headcount = i.Headcount; r.Justification = i.Notes ?? ""; r.ReasonId = i.ReasonId > 0 ? i.ReasonId : null; r.TargetStartDate = i.TargetDate;
            var superAdmin=await security.DefaultSuperAdminApproverAsync(ct,Actor);
            r.ApprovalLevels=2;
            r.FirstApproverId=i.FirstApproverId;
            r.SecondApproverId=superAdmin?.Id;
            if (i.Action == "submit")
            {
                if (superAdmin == null) throw new EmployeeRuleException("An active Super Admin account is required before submitting a hiring requisition.");
                if (!r.FirstApproverId.HasValue || r.FirstApproverId == Actor || r.SecondApproverId == r.FirstApproverId)
                    throw new RecruitmentFieldRuleException("Input.FirstApproverId", "Select a first approver who is different from you and the assigned Super Admin.");
                await security.EnsureFinalApproverCompanyAccessAsync(superAdmin.Id,ct);
                foreach (var id in new[] { r.FirstApproverId, r.SecondApproverId }.Where(x => x.HasValue))
                    if (!await security.CanApproveRequestsAsync(id!.Value, ct))
                        throw new RecruitmentFieldRuleException("Input.FirstApproverId", "Approvers must be assigned to this company and have hiring approval permission.");
            }
            r.StatusId = await RefAsync("REQUISITION_STATUS", i.Action == "submit" ? "SUBMITTED" : "DRAFT", ct);
        }
        if (!i.Id.HasValue) db.Add(r);
        Stamp(r, !i.Id.HasValue); await db.SaveChangesAsync(ct);
        if (i.Action is "save" or "submit") await SaveRequisitionVacancyDraftAsync(r, i, i.Action == "submit", ct);
        if (approvedDraft != null) await CreateApprovedRequisitionVacancyAsync(r, approvedDraft, ct);
        audit.Record("Recruitment requisition", AuditAction.Update, r.Id, "Hiring request " + i.Action, new { companyId = Company, oldStatus = old, r.StatusId });
        if(messaging!=null&&i.Action is "submit" or "approve" or "reject")await messaging.RequisitionNoticeAsync(Company,r,i.Action=="approve"&&await CodeAsync(r.StatusId,ct)=="SUBMITTED"?"next-level":i.Action,ct);
        return r.Id;
    }, ct);

    public Task<long> PostingAsync(RecruitmentWorkflowInput i, CancellationToken ct, string module = RecruitmentModuleSlugs.Vacancies) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync(i.Id.HasValue ? "edit" : "create", ct, module);
        var v = await db.Set<JobVacancy>().SingleOrDefaultAsync(v => v.Id == i.VacancyId && v.CompanyId == Company && v.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Vacancy unavailable.");
        if (v.ArchivedAt!=null || !v.IsActive || await CodeAsync(v.StatusId,ct)!="OPEN" || !await ApprovedVacancies().AnyAsync(x => x.Id == v.Id, ct)) throw new EmployeeRuleException("Only an approved, open vacancy can be published.");
        await ValidateRefAsync(i.PlatformId, "JOB_PLATFORM", ct); RecruitmentRules.Https(i.Url);
        if (string.IsNullOrWhiteSpace(i.Url)||i.PostedDate.Year < 1900 || !i.ExpiryDate.HasValue || i.ExpiryDate < i.PostedDate) throw new EmployeeRuleException("Enter an HTTPS posting URL and valid posting and expiry dates.");
        var p = i.Id.HasValue ? await db.Set<JobPosting>().SingleOrDefaultAsync(p => p.Id == i.Id && p.VacancyId == v.Id && p.DeletedAt == null, ct)
            ?? throw new EmployeeRuleException("Posting unavailable.") : new JobPosting { VacancyId = v.Id };
        if (i.Id.HasValue) Version(p, i.RowVersion); else db.Add(p);
        p.PlatformId = i.PlatformId; p.AdUrl = i.Url; p.PostedDate = i.PostedDate; p.ExpiryDate = i.ExpiryDate; p.Notes = i.Notes; p.Status = i.Action == "close" ? "REMOVED" : "ACTIVE";
        Stamp(p, !i.Id.HasValue); await db.SaveChangesAsync(ct);
        audit.Record("Recruitment posting", AuditAction.Update, p.Id, "Posting updated", new { companyId = Company }); return p.Id;
    }, ct);

    public Task<long> InviteCandidateAsync(RecruitmentWorkflowInput i, CancellationToken ct, string module = RecruitmentModuleSlugs.Vacancies) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync(i.Id.HasValue ? "edit" : "create", ct, module); await security.RequireAsync("sensitive", ct, module);
        JobApplication a;
        if (i.Id.HasValue)
        {
            a = await ApplicationAsync(i.Id.Value, ct); Version(a, i.RowVersion);
            if (await CodeAsync(a.StatusId, ct) != "INVITED") throw new EmployeeRuleException("Only an unsubmitted application can be re-invited.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(i.Name) || !new EmailAddressAttribute().IsValid(i.Email)) throw new EmployeeRuleException("Enter the candidate's name and email.");
            var vacancy = await db.Set<JobVacancy>().SingleOrDefaultAsync(x => x.Id == i.VacancyId && x.CompanyId == Company && x.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException("Select an open vacancy.");
            await EnsureVacancyAcceptingAsync(vacancy,ct);
            await OptionalReference(i.SourceId,"APPLICATION_SOURCE",ct);
            var identity=await CandidateIdentityAsync(i.Email!,ct);
            await ValidateDuplicatesAsync(new RecruitmentInput { VacancyId = vacancy.Id, PersonalEmail = i.Email, MobileNo=i.MobileNo }, ct);
            a = new JobApplication { AppliedCompanyId = Company, AppliedPositionId = vacancy.PositionId, VacancyId = vacancy.Id,
                CandidateIdentityId=identity.Id,
                ApplicationNo = await lifecycle.NumberAsync("APPLICATION_NO", "APP", ct), StatusId = await RefAsync("APPLICATION_STATUS", "INVITED", ct), ApplicationDate = Now, SourceId=i.SourceId };
            db.Add(a); Stamp(a, true); await db.SaveChangesAsync(ct);
            var p = new ApplicantPersonalDetail { ApplicationId = a.Id, FullName = i.Name.Trim(), PersonalEmail = i.Email!.Trim(), MobileNo=i.MobileNo }; db.Add(p); Stamp(p, true); await db.SaveChangesAsync(ct);
            AddHistory(a.Id, null, "", "INVITED", null);
        }
        await messaging!.InviteAsync(Company, a, "APPLICATION", null, ct); Stamp(a,false);
        audit.Record("Recruitment invitation",AuditAction.Update,a.Id,"Candidate invitation queued",new{companyId=Company,resend=i.Id.HasValue});return a.Id;
    }, ct);

    public Task<bool> FeedbackAsync(RecruitmentWorkflowInput i, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.InterviewAccessAsync(ct);
        var employee = await security.EmployeeIdAsync(ct) ?? throw new EmployeeRuleException("A linked employee is required.");
        var interview = await db.Set<ApplicationInterview>().SingleOrDefaultAsync(x => x.Id == i.Id && x.DeletedAt == null
            && db.Set<JobApplication>().Any(a => a.Id == x.ApplicationId && a.AppliedCompanyId == Company && a.DeletedAt == null && a.ArchivedAt == null)
            && db.Set<ApplicationInterviewer>().Any(p => p.InterviewId == x.Id && p.DeletedAt == null && p.WaivedAt == null && p.InterviewerEmployeeId == employee), ct)
            ?? throw new EmployeeRuleException("This interview is not assigned to you.");
        Version(interview, i.RowVersion);
        if (interview.CriteriaJson != null) throw new EmployeeRuleException("Use the structured scorecard for this interview.");
        if (interview.FeedbackLockedAt != null || interview.OnHoldAt != null || interview.ArchivedAt != null || interview.ScheduledStart > Now || await CodeAsync(interview.StatusId, ct) is "CANCELLED" or "NO_SHOW") throw new EmployeeRuleException("Feedback is not open for this interview.");
        if (i.Score is < 1 or > 5 || string.IsNullOrWhiteSpace(i.Notes)) throw new EmployeeRuleException("Enter an overall score and comments.");
        await ValidateRefAsync(i.RecommendationId, "INTERVIEW_RECOMMENDATION", ct);
        var f = await db.Set<InterviewFeedback>().SingleOrDefaultAsync(x => x.InterviewId == interview.Id && x.InterviewerEmployeeId == employee && x.DeletedAt == null, ct);
        if(f?.SubmittedAt!=null)throw new EmployeeRuleException("Your submitted evaluation is locked. A coordinator must reopen it with a reason.");
        var created = f == null; f ??= new InterviewFeedback { InterviewId = interview.Id, InterviewerEmployeeId = employee };
        if (created) db.Add(f);
        f.OverallScore = i.Score; f.RecommendationId = i.RecommendationId; f.Strengths = i.Strengths; f.Concerns = i.Concerns; f.Comments = i.Notes; f.SubmittedAt = Now; Stamp(f, created); Stamp(interview, false);
        audit.Record("Recruitment interview", AuditAction.Update, interview.Id, "Interviewer submitted feedback", new { companyId = Company, employeeId = employee }); return true;
    }, ct);

    public Task<bool> DecisionAsync(RecruitmentWorkflowInput i, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        if (!await CanUserApproveInterviewDecisionAsync(i.ApplicationId, null, ct)) throw new EmployeeRuleException("You are not authorized to record hiring decisions for this interview.");
        var a = await ApplicationAsync(i.ApplicationId, ct); Version(a, i.RowVersion);
        if (await CodeAsync(a.StatusId, ct) != "INTERVIEW") throw new EmployeeRuleException("Decisions require the Interview stage.");
        var interview = await db.Set<ApplicationInterview>().Where(x => x.ApplicationId == a.Id && x.DeletedAt == null).OrderByDescending(x => x.RoundNo).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct)
            ?? throw new EmployeeRuleException("Schedule an interview first.");
        if(await BlindInterviewAsync(a.Id,ct)!=null)throw new EmployeeRuleException("Complete your independent evaluation before making a hiring decision.");
        InterviewReason(i.Notes);
        if(interview.OnHoldAt!=null)
        {
            if(i.Action!="RESUME")throw new EmployeeRuleException("Resume the interview decision before continuing.");
            interview.OnHoldAt=null;Stamp(interview,false);Stamp(a,false);InterviewEvent(interview,"RESUMED",i.Notes!);AddHistory(a.Id,null,"INTERVIEW","INTERVIEW","RESUME: "+i.Notes);return true;
        }
        if(i.Action=="RESUME")throw new EmployeeRuleException("This interview is not on hold.");
        if(interview.FeedbackLockedAt!=null)throw new EmployeeRuleException("This round already has a final decision.");
        var interviewStatus=await CodeAsync(interview.StatusId,ct);
        var exceptionRound=interviewStatus is "CANCELLED" or "NO_SHOW";
        if(exceptionRound&&i.Action is not ("NEXT_ROUND" or "REJECT" or "HOLD"))throw new EmployeeRuleException("A cancelled or no-show round permits Next round, Hold or Reject with a reason; it cannot proceed directly to an offer.");
        if(await db.Set<ApplicationDecision>().AnyAsync(d=>d.InterviewId==interview.Id&&d.DeletedAt==null&&db.ReferenceValues.Any(r=>r.Id==d.DecisionId&&r.ValueCode=="NEXT_ROUND"),ct))
            throw new EmployeeRuleException("The next round was already requested. Schedule and complete it before recording another decision.");
        if(!exceptionRound)
        {
            if(!await AllInterviewEvaluationsResolvedAsync(interview.Id,ct))
                throw new EmployeeRuleException("Resolve every required evaluation before deciding.");
            var activePanelCount=await db.Set<ApplicationInterviewer>().CountAsync(p=>p.InterviewId==interview.Id&&p.DeletedAt==null&&p.WaivedAt==null,ct);
            if(interview.EvaluationsReleasedAt==null)
            {
                if(activePanelCount<=1)
                {
                    interview.EvaluationsReleasedAt=Now;
                    interview.EvaluationsReleasedBy=Actor;
                }
                else throw new EmployeeRuleException("Resolve every required evaluation and release the round before deciding.");
            }
            if(interviewStatus!="COMPLETED")
            {
                if(interviewStatus is "SCHEDULED" or "RESCHEDULED"&&interview.ScheduledStart<=Now)
                {
                    interview.StatusId=await lifecycle.ReferenceAsync("INTERVIEW_STATUS","COMPLETED",ct);
                    interview.OutcomeId??=await db.ReferenceValues.Where(r=>r.ReferenceType.TypeCode=="INTERVIEW_OUTCOME"&&r.ValueCode=="COMPLETED"&&r.DeletedAt==null).Select(r=>(long?)r.Id).FirstOrDefaultAsync(ct);
                    interview.DecisionDueDate??=RecruitmentRules.DecisionDue(await TodayAsync(ct),settings==null?3:await settings.NumberAsync(Company,"RECRUITMENT_DECISION_DAYS",3,1,30,ct));
                }
                else throw new EmployeeRuleException("Complete the latest interview first.");
            }
        }
        if (i.Action is not ("OFFER" or "REJECT" or "HOLD" or "NEXT_ROUND") || string.IsNullOrWhiteSpace(i.Notes)) throw new EmployeeRuleException("Select a decision and enter its reason.");
        // Rule 1: Optional company policy requiring the vacancy's HiringManagerId to endorse/recommend Hire before proceeding to Offer.
        if (i.Action == "OFFER" && settings != null && await settings.NumberAsync(Company, "RECRUITMENT_REQUIRE_HIRING_MANAGER_ENDORSEMENT", 0, 0, 1, ct) == 1)
        {
            var hiringManagerId = await db.Set<JobVacancy>().Where(v => v.Id == a.VacancyId && v.CompanyId == Company).Select(v => v.HiringManagerId).FirstOrDefaultAsync(ct);
            if (hiringManagerId.HasValue)
            {
                var hmApproved = await (from f in db.Set<InterviewFeedback>()
                                        join iRound in db.Set<ApplicationInterview>() on f.InterviewId equals iRound.Id
                                        join rv in db.ReferenceValues on f.RecommendationId equals rv.Id
                                        where iRound.ApplicationId == a.Id && iRound.DeletedAt == null
                                        && f.InterviewerEmployeeId == hiringManagerId.Value && f.DeletedAt == null && f.SubmittedAt != null
                                        && (rv.ValueCode == "HIRE" || rv.ValueCode == "STRONG_HIRE")
                                        select f.Id).AnyAsync(ct);
                if (!hmApproved)
                    throw new EmployeeRuleException("Company policy requires the vacancy's Hiring Manager to submit a Hire recommendation before proceeding to an offer.");
            }
        }
        var d = new ApplicationDecision { ApplicationId = a.Id, InterviewId = interview.Id, DecisionId = await RefAsync("HIRING_DECISION", i.Action, ct), Reason = i.Notes,
            DecidedByUserId = security.Actor, DecidedAt = Now }; db.Add(d); Stamp(d, true);
        if(i.Action=="HOLD")interview.OnHoldAt=Now;else interview.FeedbackLockedAt=Now;
        Stamp(interview, false);InterviewEvent(interview,i.Action,i.Notes!);
        if (i.Action is "OFFER" or "REJECT") await MoveApplicationAsync(a, i.Action == "OFFER" ? "OFFER" : "REJECTED", i.Notes, ct);
        else AddHistory(a.Id, null, "INTERVIEW", "INTERVIEW", i.Action + ": " + i.Notes);
        Stamp(a,false);
        if(i.Action=="REJECT"&&i.SendRejectionEmail&&messaging!=null)
        {
            var email=await db.Set<ApplicantPersonalDetail>().Where(p=>p.ApplicationId==a.Id&&p.DeletedAt==null).Select(p=>p.PersonalEmail).SingleAsync(ct);
            if(!string.IsNullOrWhiteSpace(email))await messaging.QueueAsync(Company,a.Id,"REJECTION",$"rejection:{a.Id}:{interview.Id}",new(email,"Your application update","Thank you for your interest and time. We will not be progressing your application for this vacancy. Please contact the recruitment team if you have questions."),ct);
        }
        return true;
    }, ct);

    public Task<bool> TaskAsync(RecruitmentWorkflowInput i, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);
        var t = await db.Set<OnboardingTask>().SingleOrDefaultAsync(t => t.Id == i.Id && t.DeletedAt == null
            && db.Set<OnboardingCase>().Any(o => o.Id == t.OnboardingCaseId && o.DeletedAt == null && o.ArchivedAt == null && o.CompletedAt == null && db.Employees.Any(e => e.Id == o.EmployeeId && e.CompanyId == Company && e.DeletedAt == null)), ct)
            ?? throw new EmployeeRuleException("Onboarding task unavailable.");
        Version(t, i.RowVersion);
        if (i.AssignedUserId.HasValue && !await security.UserAssignedAsync(i.AssignedUserId.Value, ct))
            throw new EmployeeRuleException("Choose a user assigned to this company.");
        var previousAssignee = t.AssignedToUserId;
        t.AssignedToUserId = i.AssignedUserId;
        t.DueDate = i.TargetDate?.ToDateTime(TimeOnly.MinValue);
        t.StatusId = await RefAsync("ONBOARDING_TASK_STATUS", i.Action == "complete" ? "COMPLETED" : "IN_PROGRESS", ct);
        t.CompletedAt = i.Action == "complete" ? Now : null;
        Stamp(t, false);

        if (i.Action == "complete" && t.TaskCode == "DEPENDANTS")
        {
            var obCase = await db.Set<OnboardingCase>().SingleOrDefaultAsync(c => c.Id == t.OnboardingCaseId && c.DeletedAt == null, ct);
            if (obCase != null && !obCase.DependantsReviewed)
            {
                obCase.DependantsReviewed = true;
                Stamp(obCase, false);
            }
        }

        await db.SaveChangesAsync(ct);
        await RefreshOnboardingCaseStageAsync(t.OnboardingCaseId, ct);

        if (messaging != null && i.AssignedUserId.HasValue && i.AssignedUserId != previousAssignee)
        {
            var empName = await (from c in db.Set<OnboardingCase>()
                                 join e in db.Employees on c.EmployeeId equals e.Id
                                 where c.Id == t.OnboardingCaseId
                                 select e.FullName).FirstOrDefaultAsync(ct) ?? "Employee";
            await messaging.OnboardingTaskAssignedNoticeAsync(Company, t, empName, i.AssignedUserId.Value, ct);
        }

        audit.Record("Onboarding task", AuditAction.Update, t.Id, "Onboarding task updated", new { companyId = Company, t.StatusId });
        return true;
    }, ct);

    public Task<bool> ChangeOnboardingStageAsync(long caseId, long targetStageId, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);
        var o = await db.Set<OnboardingCase>().SingleOrDefaultAsync(c => c.Id == caseId && c.DeletedAt == null
            && db.Employees.Any(e => e.Id == c.EmployeeId && e.CompanyId == Company && e.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException("Onboarding case unavailable.");

        var stages = await db.Set<OnboardingStageDefinition>()
            .Where(s => (s.CompanyId == null || s.CompanyId == Company) && s.IsActive && s.DeletedAt == null)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);

        var targetStage = stages.SingleOrDefault(s => s.Id == targetStageId)
            ?? throw new EmployeeRuleException("Target onboarding stage unavailable.");

        var currentStage = stages.SingleOrDefault(s => s.Id == o.CurrentStageId);

        if (currentStage == null || targetStage.Sequence > currentStage.Sequence || targetStage.IsFinalStage)
        {
            List<string> incompleteTasks;
            if (targetStage.IsFinalStage)
            {
                incompleteTasks = await (from t in db.Set<OnboardingTask>()
                                         where t.OnboardingCaseId == o.Id && t.DeletedAt == null && t.IsRequired && t.CompletedAt == null
                                         select t.TaskName).ToListAsync(ct);
            }
            else
            {
                var stageIdsToCheck = stages
                    .Where(s => currentStage == null || (s.Sequence >= currentStage.Sequence && s.Sequence < targetStage.Sequence))
                    .Select(s => s.Id)
                    .ToList();

                incompleteTasks = await (from t in db.Set<OnboardingTask>()
                                         where t.OnboardingCaseId == o.Id && t.DeletedAt == null && t.IsRequired && t.CompletedAt == null
                                               && t.StageDefinitionId.HasValue && stageIdsToCheck.Contains(t.StageDefinitionId.Value)
                                         select t.TaskName).ToListAsync(ct);
            }

            if (incompleteTasks.Count > 0)
            {
                throw new EmployeeRuleException($"Cannot advance to '{targetStage.StageName}'. Incomplete required task(s): {string.Join(", ", incompleteTasks)}.");
            }
        }

        if (targetStage.IsFinalStage)
        {
            if (o.EmployeeId.HasValue)
            {
                var hasBank = await db.EmployeeBankAccounts.AnyAsync(b => b.EmployeeId == o.EmployeeId.Value && b.IsPrimary && b.DeletedAt == null, ct);
                var hasEmergency = await db.EmployeeEmergencyContacts.AnyAsync(c => c.EmployeeId == o.EmployeeId.Value, ct);
                var dependantsTaskDone = o.DependantsReviewed || await db.Set<OnboardingTask>().AnyAsync(t => t.OnboardingCaseId == o.Id && t.TaskCode == "DEPENDANTS" && t.CompletedAt != null && t.DeletedAt == null, ct);
                if (!hasBank || !hasEmergency || !dependantsTaskDone)
                {
                    throw new EmployeeRuleException("Record a primary bank account, an emergency contact and confirm the dependants review before completing onboarding.");
                }
            }
            o.StatusId = await RefAsync("ONBOARDING_STATUS", "COMPLETED", ct);
            o.CompletedAt = Now;
        }
        else if (o.CompletedAt != null)
        {
            o.CompletedAt = null;
            o.StatusId = await RefAsync("ONBOARDING_STATUS", "IN_PROGRESS", ct);
        }

        o.CurrentStageId = targetStage.Id;
        Stamp(o, false);
        await db.SaveChangesAsync(ct);
        audit.Record("Onboarding", AuditAction.Update, o.Id, $"Onboarding stage updated to {targetStage.StageName}",
            new { companyId = Company, targetStageId, stageName = targetStage.StageName });
        return true;
    }, ct);

    public Task<bool> SendWelcomeAboardPackAsync(long caseId, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        await security!.RequireAsync("edit", ct, RecruitmentModuleSlugs.Offers);
        var o = await db.Set<OnboardingCase>().SingleOrDefaultAsync(c => c.Id == caseId && c.DeletedAt == null
            && db.Employees.Any(e => e.Id == c.EmployeeId && e.CompanyId == Company && e.DeletedAt == null), ct)
            ?? throw new EmployeeRuleException("Onboarding case unavailable.");

        if (messaging == null) throw new EmployeeRuleException("Messaging service unavailable.");
        await messaging.SendWelcomeAboardAsync(Company, o, ct);
        audit.Record("Onboarding", AuditAction.Update, o.Id, "Welcome Aboard email pack sent", new { companyId = Company, caseId = o.Id });
        return true;
    }, ct);

    public async Task RefreshOnboardingCaseStageAsync(long onboardingCaseId, CancellationToken ct)
    {
        var o = await db.Set<OnboardingCase>().SingleOrDefaultAsync(c => c.Id == onboardingCaseId && c.DeletedAt == null, ct);
        if (o == null || o.CompletedAt != null) return;

        var stages = await db.Set<OnboardingStageDefinition>()
            .Where(s => (s.CompanyId == null || s.CompanyId == Company) && s.IsActive && s.DeletedAt == null)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);
        if (stages.Count == 0) return;

        var tasks = await db.Set<OnboardingTask>()
            .Where(t => t.OnboardingCaseId == o.Id && t.DeletedAt == null)
            .ToListAsync(ct);

        OnboardingStageDefinition? activeStage = null;
        foreach (var s in stages.Where(s => !s.IsFinalStage))
        {
            var stageTasks = tasks.Where(t => t.StageDefinitionId == s.Id).ToList();
            var hasIncompleteRequired = stageTasks.Any(t => t.IsRequired && t.CompletedAt == null);
            if (hasIncompleteRequired)
            {
                activeStage = s;
                break;
            }
        }

        activeStage ??= stages.LastOrDefault(s => !s.IsFinalStage) ?? stages[0];
        if (o.CurrentStageId != activeStage.Id)
        {
            o.CurrentStageId = activeStage.Id;
            Stamp(o, false);
        }
    }
}
