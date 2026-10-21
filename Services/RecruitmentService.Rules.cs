using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class RecruitmentService
{
    private Task<string> CodeAsync(long? id,CancellationToken ct) => db.ReferenceValues.Where(r=>r.Id==id).Select(r=>r.ValueCode).SingleAsync(ct);
    private void AddHistory(long app,long? offer,string from,string to,string? reason)
    {
        db.Add(new RecruitmentStatusHistory { ApplicationId=app,OfferId=offer,OldStatus=from,NewStatus=to,
            Reason=reason,ActorKind=publicCompany.HasValue?"CANDIDATE":"HR",CreatedAt=Now,CreatedBy=Actor });
        audit.Record("JobApplication",AuditAction.Update,app,"Recruitment status changed.",
            new { companyId=Company, applicationId=app, offerId=offer, oldStatus=from, newStatus=to, candidateAction=publicCompany.HasValue });
    }
    private async Task MoveApplicationAsync(JobApplication a,string status,string? reason,CancellationToken ct,bool reopen=false)
    {
        var previous=await CodeAsync(a.StatusId,ct);
        if(previous==status)return;
        if(!RecruitmentRules.CanMoveApplication(previous,status,reopen))throw new EmployeeRuleException($"An application in {previous} cannot move to {status}.");
        if(status is "ON_HOLD" or "REJECTED" or "WITHDRAWN" || reopen)
            if(string.IsNullOrWhiteSpace(reason))throw new EmployeeRuleException("Enter a reason for this decision.");
        if(reopen)
        {
            if(security==null || publicCompany.HasValue)throw new EmployeeRuleException("Reopening requires recruitment approval permission.");
            await security.RequireAsync("approve",ct,RecruitmentModuleSlugs.Candidates);
            if(await db.Set<JobOffer>().AnyAsync(o=>o.ApplicationId==a.Id&&o.DeletedAt==null&&o.AcceptedAt!=null,ct))
                throw new EmployeeRuleException("This application already has an accepted offer.");
        }
        a.StatusId=await RefAsync("APPLICATION_STATUS",status,ct);
        a.RejectionReason=status is "REJECTED" or "WITHDRAWN"?reason:null;
        if(status=="SHORTLISTED"&&a.ShortlistedAt==null)a.ShortlistedAt=Now;
        Stamp(a,false);AddHistory(a.Id,null,previous,status,reason);
        if(status is "REJECTED" or "WITHDRAWN")
        {
            foreach(var invitation in await db.Set<ApplicationInvitation>().Where(x=>x.ApplicationId==a.Id&&x.ConsumedAt==null&&x.RevokedAt==null).ToListAsync(ct))
            {invitation.RevokedAt=Now;Stamp(invitation,false);}
        }
    }
    private async Task ValidateDuplicatesAsync(RecruitmentInput i,CancellationToken ct)
    {
        var index=string.IsNullOrWhiteSpace(i.IdentityNumber)?null:protector.BlindIndex(i.IdentityNumber);
        var email=RecruitmentRules.Email(i.PersonalEmail);
        // One email per vacancy, irrespective of headcount or record status.
        // Retained/archived records and legacy profiles also reserve their email.
        if(email.Length>0&&await db.Set<JobApplication>().AnyAsync(a=>a.AppliedCompanyId==Company&&a.VacancyId==i.VacancyId&&a.Id!=i.Id
            &&(db.Set<ApplicantPersonalDetail>().Any(p=>p.ApplicationId==a.Id&&p.PersonalEmail!=null&&p.PersonalEmail.Trim().ToUpper()==email)
                ||db.Set<RecruitmentCandidateIdentity>().Any(c=>c.Id==a.CandidateIdentityId&&c.CompanyId==Company&&c.NormalizedEmail==email)),ct))
            throw new RecruitmentFieldRuleException("Input.PersonalEmail","This email has already been used for this job vacancy. Use your original private link or contact HR. You can apply to a different vacancy with the same email.");
        var phone=RecruitmentRules.Phone(i.MobileNo);
        var candidates=await (from a in db.Set<JobApplication>() join p in db.Set<ApplicantPersonalDetail>() on a.Id equals p.ApplicationId
            where a.AppliedCompanyId==Company&&a.Id!=i.Id&&a.DeletedAt==null&&p.DeletedAt==null
            join status in db.ReferenceValues on a.StatusId equals status.Id
            select new {a.VacancyId,Status=status.ValueCode,p.PersonalEmail,p.MobileNo,p.NricOrPassportBlindIndex}).ToListAsync(ct);
        var matches=candidates.Where(p=>(email.Length>0&&RecruitmentRules.Email(p.PersonalEmail)==email)
            ||(phone.Length>0&&RecruitmentRules.Phone(p.MobileNo)==phone)
            ||(index!=null&&p.NricOrPassportBlindIndex!=null&&index.SequenceEqual(p.NricOrPassportBlindIndex))).ToList();
        if(matches.Any(p=>p.VacancyId==i.VacancyId&&((p.Status is not ("REJECTED" or "WITHDRAWN"))||settings?.AllowReapplication==false)))throw new EmployeeRuleException(publicCompany.HasValue
            ?"An application may already exist. Contact the recruitment team for help."
            :"This person already has an application for this vacancy. Open the existing record.");
        if(!publicCompany.HasValue && matches.Count>0&&!i.AcknowledgeRecruitmentDuplicate)
            throw new EmployeeRuleException("Possible previous applicant: another application matches this email, phone or identity. Review and acknowledge before saving.");
        if(!publicCompany.HasValue&&index!=null&&!i.AcknowledgeRecruitmentDuplicate
            &&await db.Employees.AnyAsync(e=>e.CompanyId==Company&&e.DeletedAt==null&&db.EmployeePersonalProfiles.Any(p=>p.EmployeeId==e.Id&&p.DeletedAt==null&&p.NricOrPassportBlindIndex==index),ct))
            throw new EmployeeRuleException("This identity matches an employee. Review the possible rehire and acknowledge before saving.");
    }
    private async Task ValidateVacancyAsync(JobVacancy v,Position p,RecruitmentInput i,string oldStatus,CancellationToken ct)
    {
        await OptionalReference(i.VacancyEmploymentTypeId,"EMPLOYMENT_TYPE",ct);
        if(i.VacancyBranchId.HasValue&&!await db.BranchSites.AnyAsync(b=>b.Id==i.VacancyBranchId&&b.CompanyId==Company&&b.IsActive&&b.DeletedAt==null,ct))
            throw new EmployeeRuleException("Select a branch in this company.");
        if(i.SalaryMinimum<0||i.SalaryMaximum<0||i.SalaryMaximum<i.SalaryMinimum)throw new EmployeeRuleException("Review the vacancy salary range.");
        var band = await db.CompanyJobGrades.AsNoTracking().FirstOrDefaultAsync(g => g.CompanyId == Company && g.JobGradeId == p.JobGradeId && g.IsActive && g.DeletedAt == null, ct);
        if (band != null)
        {
            if (i.SalaryMinimum.HasValue && i.SalaryMinimum.Value < band.MinimumSalary)
                throw new RecruitmentFieldRuleException("Input.SalaryMinimum", $"Proposed salary minimum cannot be less than the job grade minimum of RM {band.MinimumSalary:N2}.");
            if (i.SalaryMaximum.HasValue && i.SalaryMaximum.Value > band.MaximumSalary)
                throw new RecruitmentFieldRuleException("Input.SalaryMaximum", $"Proposed salary maximum cannot exceed the job grade maximum of RM {band.MaximumSalary:N2}.");
        }
        if(i.Id.HasValue&&v.RequisitionId!=i.RequisitionId)throw new EmployeeRuleException("An existing vacancy cannot change its hiring request.");
        if(!i.RequisitionId.HasValue)
        {
            if(!i.Id.HasValue)throw new EmployeeRuleException("Select an approved hiring requisition before creating a vacancy.");
            if(i.Status=="OPEN")throw new EmployeeRuleException("This legacy vacancy is not linked to an approved requisition and cannot be opened.");
        }
        else
        {
            var r=await db.Set<JobRequisition>().SingleOrDefaultAsync(r=>r.Id==i.RequisitionId&&r.CompanyId==Company&&r.DeletedAt==null&&r.ArchivedAt==null,ct)
                ??throw new EmployeeRuleException("Hiring request is unavailable.");
            var requestStatus=await CodeAsync(r.StatusId,ct);
            if((requestStatus!="APPROVED"&&!(i.Id.HasValue&&requestStatus=="FULFILLED"))||r.PositionId!=p.Id)throw new EmployeeRuleException("Choose an approved request for this position.");
            var allocated=await db.Set<JobVacancy>().Where(x=>x.RequisitionId==r.Id&&x.DeletedAt==null&&x.Id!=v.Id
                &&!db.ReferenceValues.Any(s=>s.Id==x.StatusId&&s.ValueCode=="CANCELLED")).SumAsync(x=>(int?)x.Openings,ct)??0;
            var proposed=i.Status=="CANCELLED"?0:i.Openings;
            if(allocated+proposed>r.Headcount)throw new EmployeeRuleException($"Only {Math.Max(0,r.Headcount-allocated)} approved opening(s) remain on this requisition.");
            i.TargetStartDate=r.TargetStartDate;
        }
        var committed=await ReservedOpeningsAsync(v.Id,ct);
        if(i.Openings<committed)throw new EmployeeRuleException("Openings cannot be fewer than accepted offers and completed hires.");
        if(i.Status is "CLOSED" or "CANCELLED"&&i.Id.HasValue&&oldStatus!=i.Status)
        {
            if(!i.ConfirmVacancyClosure&&await db.Set<JobApplication>().AnyAsync(a=>a.VacancyId==v.Id&&a.DeletedAt==null&&a.ConvertedEmployeeId==null
                &&db.ReferenceValues.Any(r=>r.Id==a.StatusId&&r.ValueCode!="REJECTED"&&r.ValueCode!="WITHDRAWN"),ct))
                throw new EmployeeRuleException("This vacancy has applications in progress. Confirm closure; their records remain available for HR follow-up.");
            var today=await TodayAsync(ct);
            if(await db.Set<JobPosting>().AnyAsync(posting=>posting.VacancyId==v.Id&&posting.DeletedAt==null&&posting.Status=="ACTIVE"
                &&(posting.ExpiryDate==null||posting.ExpiryDate>=today),ct))
                throw new EmployeeRuleException("Remove or expire every active job posting before closing or cancelling this vacancy.");
        }
        if(i.Status=="OPEN"&&p.MaximumHeadcount.HasValue)
        {
            var occupied=await db.Employees.CountAsync(e=>e.CompanyId==Company&&e.PositionId==p.Id&&e.IsActive&&e.DeletedAt==null,ct);
            var otherVacancies=await db.Set<JobVacancy>().Where(x=>x.CompanyId==Company&&x.PositionId==p.Id&&x.Id!=v.Id&&x.DeletedAt==null&&x.IsActive).Select(x=>new{x.Id,x.Openings}).ToListAsync(ct);
            var other=0;
            foreach(var vacancy in otherVacancies)other+=Math.Max(0,vacancy.Openings-await db.Set<JobApplication>().CountAsync(a=>a.VacancyId==vacancy.Id&&a.ConvertedEmployeeId!=null&&a.DeletedAt==null,ct));
            // Existing hires already consume occupied headcount; subtract them from this vacancy's demand.
            var filled=await db.Set<JobApplication>().CountAsync(a=>a.VacancyId==v.Id&&a.ConvertedEmployeeId!=null&&a.DeletedAt==null,ct);
            if(occupied+other+i.Openings-filled>p.MaximumHeadcount)
            {
                if(string.IsNullOrWhiteSpace(i.OverrideReason)||security==null)throw new EmployeeRuleException("This vacancy exceeds the position headcount limit. An approver must enter an override reason.");
                await security.RequireAsync("approve",ct,RecruitmentModuleSlugs.Vacancies);
            }
        }
        v.RequisitionId=i.RequisitionId;v.BranchId=i.VacancyBranchId;v.EmploymentTypeId=i.VacancyEmploymentTypeId;
        v.SalaryMinimum=i.SalaryMinimum;v.SalaryMaximum=i.SalaryMaximum;v.Requirements=i.Requirements;v.OverrideReason=i.OverrideReason;
        v.TargetStartDate=i.TargetStartDate;
    }

    private async Task UpdateRequisitionAllocationAsync(long? requisitionId,CancellationToken ct)
    {
        if(!requisitionId.HasValue)return;
        var request=await db.Set<JobRequisition>().SingleAsync(r=>r.Id==requisitionId&&r.CompanyId==Company&&r.DeletedAt==null,ct);
        var allocated=await db.Set<JobVacancy>().Where(v=>v.RequisitionId==request.Id&&v.DeletedAt==null
            &&!db.ReferenceValues.Any(s=>s.Id==v.StatusId&&s.ValueCode=="CANCELLED")).SumAsync(v=>(int?)v.Openings,ct)??0;
        var current=await CodeAsync(request.StatusId,ct);
        var target=allocated>=request.Headcount?"FULFILLED":"APPROVED";
        if((current is "APPROVED" or "FULFILLED")&&current!=target)
        {
            request.StatusId=await RefAsync("REQUISITION_STATUS",target,ct);
            Stamp(request,false);
        }
    }
    private Task<int> ReservedOpeningsAsync(long vacancy,CancellationToken ct) => db.Set<JobApplication>().CountAsync(a=>a.VacancyId==vacancy&&a.DeletedAt==null
        &&(a.ConvertedEmployeeId!=null||db.Set<JobOffer>().Any(o=>o.ApplicationId==a.Id&&o.DeletedAt==null&&o.AcceptedAt!=null)),ct);
    private async Task ValidateInterviewAsync(JobApplication a,RecruitmentInput i,CancellationToken ct)
    {
        var stage=await CodeAsync(a.StatusId,ct);
        var directInterview = stage == "SHORTLISTED" && settings?.RequireFillUpBeforeInterview == false;
        var formSubmitted = stage == "SHORTLISTED" && await db.Set<ApplicantFillUpForm>().AnyAsync(f => f.ApplicationId == a.Id && f.DeletedAt == null && (f.Status == "FILLUP_SUBMITTED" || f.Status == "SUBMITTED"), ct);
        if(!directInterview && !formSubmitted && stage is not ("READY_FOR_INTERVIEW" or "INTERVIEW"))
            throw new EmployeeRuleException("The applicant must complete the employee fill-up form and be marked Ready for Interview before an interview can be scheduled.");
        if(i.Status=="COMPLETED"&&!i.OutcomeId.HasValue)throw new EmployeeRuleException("Record an outcome before completing the interview.");
        RecruitmentRules.Https(i.MeetingUrl);
        if(i.InterviewerIds.Count==0||i.InterviewerIds.Count>20||i.InterviewerIds.Distinct().Count()!=i.InterviewerIds.Count
            ||!i.LeadInterviewerId.HasValue||!i.InterviewerIds.Contains(i.LeadInterviewerId.Value))
            throw new EmployeeRuleException("Choose interviewers and one lead interviewer.");
        if(await db.Employees.CountAsync(e=>i.InterviewerIds.Contains(e.Id)&&e.CompanyId==Company&&e.IsActive&&e.DeletedAt==null,ct)!=i.InterviewerIds.Count)
            throw new EmployeeRuleException("Every interviewer must be an active employee in this company.");
        var other=db.Set<ApplicationInterview>().Where(x=>x.Id!=i.Id&&x.DeletedAt==null);
        // Rule 2: A cancelled interview is retained as history; only non-cancelled appointments occupy the round slot.
        if(await other.AnyAsync(x=>x.ApplicationId==a.Id&&x.RoundNo==i.RoundNo&&x.CancelledAt==null&&!db.ReferenceValues.Any(r=>r.Id==x.StatusId&&r.ValueCode=="CANCELLED"),ct))
            throw new EmployeeRuleException("This interview round already has an active or completed appointment.");
        if(i.Status is "SCHEDULED" or "RESCHEDULED")
        {
            var busy=other.Where(x=>x.ScheduledStart<i.ScheduledEnd&&x.ScheduledEnd>i.ScheduledStart
                &&db.ReferenceValues.Any(r=>r.Id==x.StatusId&&(r.ValueCode=="SCHEDULED"||r.ValueCode=="RESCHEDULED")));
            if(await busy.AnyAsync(x=>x.ApplicationId==a.Id,ct))throw new EmployeeRuleException("This applicant already has an overlapping interview.");
            if(await busy.AnyAsync(x=>db.Set<ApplicationInterviewer>().Any(p=>p.InterviewId==x.Id&&p.DeletedAt==null&&i.InterviewerIds.Contains(p.InterviewerEmployeeId??0)),ct))
            {
                if(!i.AcknowledgeInterviewClash)throw new EmployeeRuleException("An interviewer has another appointment at this time. Review the clash before continuing.");
                InterviewReason(i.OverrideReason);await security!.RequireInterviewCoordinatorAsync(ct);
                audit.Record("Recruitment interview",AuditAction.Update,i.Id??0,"Scheduling conflict override",new{companyId=Company,reason=i.OverrideReason});
            }
        }
    }
    private async Task SaveInterviewersAsync(ApplicationInterview interview,RecruitmentInput i,CancellationToken ct)
    {
        var current=await db.Set<ApplicationInterviewer>().Where(x=>x.InterviewId==interview.Id&&x.DeletedAt==null).ToListAsync(ct);
        var panelChanged=i.Id.HasValue&&(!current.Select(x=>x.InterviewerEmployeeId??0).ToHashSet().SetEquals(i.InterviewerIds)
            ||current.FirstOrDefault(x=>x.IsLeadInterviewer)?.InterviewerEmployeeId!=i.LeadInterviewerId);
        if(panelChanged)
        {
            await security!.RequireInterviewCoordinatorAsync(ct);InterviewReason(i.Reason);
            interview.EvaluationsReleasedAt=null;interview.EvaluationsReleasedBy=null;
            InterviewEvent(interview,"PANEL_CHANGED",i.Reason!);
        }
        foreach(var row in current)
            if(!i.InterviewerIds.Contains(row.InterviewerEmployeeId??0))
            {
                row.DeletedAt=Now;Stamp(row,false);
            }
            else {row.IsLeadInterviewer=row.InterviewerEmployeeId==i.LeadInterviewerId;Stamp(row,false);}
        foreach(var id in i.InterviewerIds.Except(current.Select(x=>x.InterviewerEmployeeId??0)))
        {
            var removed=await db.Set<ApplicationInterviewer>().IgnoreQueryFilters().Where(p=>p.InterviewId==interview.Id&&p.InterviewerEmployeeId==id&&p.DeletedAt!=null).OrderByDescending(p=>p.Id).FirstOrDefaultAsync(ct);
            if(removed!=null){removed.DeletedAt=null;removed.WaivedAt=null;removed.WaivedBy=null;removed.WaiverReason=null;removed.IsLeadInterviewer=id==i.LeadInterviewerId;Stamp(removed,false);}
            else db.Add(new ApplicationInterviewer{InterviewId=interview.Id,InterviewerEmployeeId=id,IsLeadInterviewer=id==i.LeadInterviewerId,CreatedAt=Now,CreatedBy=Actor});
        }
    }
    private async Task<string?> DecideOfferAsync(JobApplication a,JobOffer o,string decision,string? reason,CancellationToken ct)
    {
        string? preHireToken = null;
        if(decision=="ACCEPTED"&&!publicCompany.HasValue&&security!=null)await security.RequireAsync("approve",ct,RecruitmentModuleSlugs.Offers);
        if(decision=="EXPIRED"&&o.ExpiryDate>=await TodayAsync(ct))throw new EmployeeRuleException("An offer cannot be marked expired before its expiry date.");
        if(await CodeAsync(o.StatusId,ct)!="SENT"||await CodeAsync(a.StatusId,ct)!="OFFER")
            throw new EmployeeRuleException("This offer is no longer awaiting a response.");
        if(decision=="ACCEPTED")
        {
            if(o.ExpiryDate<await TodayAsync(ct))throw new EmployeeRuleException("The offer has expired.");
            if(await db.Set<JobOffer>().AnyAsync(x=>x.ApplicationId==a.Id&&x.Id!=o.Id&&x.AcceptedAt!=null&&x.DeletedAt==null,ct))
                throw new EmployeeRuleException("This application already has an accepted offer.");
            var vacancy=await db.Set<JobVacancy>().SingleAsync(v=>v.Id==a.VacancyId&&v.CompanyId==Company&&v.DeletedAt==null,ct);
            if(await ReservedOpeningsAsync(vacancy.Id,ct)>=vacancy.Openings)throw new EmployeeRuleException("All vacancy openings have been committed.");
            o.AcceptedAt=Now;
            audit.Record("Job offer",AuditAction.Update,o.Id,"Offer accepted",new{companyId=Company,applicationId=a.Id,offerNo=o.OfferNo});
        }
        else
        {
            // Keep the application in the OFFER stage when an offer is declined or expires so HR can determine the next action.
            if(decision is "REJECTED" or "DECLINED"&&string.IsNullOrWhiteSpace(reason))throw new EmployeeRuleException("Enter a reason for declining the offer.");
            o.RejectedAt=decision is "REJECTED" or "DECLINED"?Now:null;
            o.RejectionReason=reason?.Trim() ?? (decision=="EXPIRED"?"Offer expired":null);
            foreach(var inv in await db.Set<ApplicationInvitation>().Where(x=>x.ApplicationId==a.Id&&x.OfferId==o.Id&&x.ConsumedAt==null&&x.RevokedAt==null).ToListAsync(ct))
            {
                inv.RevokedAt=Now;
                inv.UpdatedAt=Now;
            }
            audit.Record("Job offer",AuditAction.Update,o.Id,$"Offer {decision.ToLowerInvariant()}",new{companyId=Company,applicationId=a.Id,offerNo=o.OfferNo,reason=o.RejectionReason});
        }
        o.StatusId=await RefAsync("OFFER_STATUS",decision,ct);Stamp(o,false);Stamp(a,false);
        if(decision=="ACCEPTED"&&messaging!=null)preHireToken=await messaging.PreHireAsync(Company,a,o,ct);
        if(messaging!=null)await messaging.RecruiterNoticeAsync(Company,a,"OFFER_RESPONSE_RECEIVED",$"offer-response:{o.Id}:{decision}","The candidate's offer response is "+decision+". Review the application in HRMS.",ct);
        return preHireToken;
    }
    public Task<bool> EnsureOnboardingCaseReadyAsync(long caseId, CancellationToken ct) => lifecycle.TransactionAsync(async () =>
    {
        var o = await db.Set<OnboardingCase>().SingleOrDefaultAsync(c => c.Id == caseId && c.DeletedAt == null, ct);
        if (o == null || !o.EmployeeId.HasValue) return false;
        await EnsureOnboardingTasksAsync(o, ct);
        await db.SaveChangesAsync(ct);
        return true;
    }, ct);

    private async Task EnsureOnboardingTasksAsync(OnboardingCase o, CancellationToken ct)
    {
        var pending = await RefAsync("ONBOARDING_TASK_STATUS", "PENDING", ct);
        var completedStatus = await RefAsync("ONBOARDING_TASK_STATUS", "COMPLETED", ct);
        var hasBank = o.EmployeeId.HasValue && await db.EmployeeBankAccounts.AnyAsync(b => b.EmployeeId == o.EmployeeId && b.DeletedAt == null, ct);
        var hasEmergency = o.EmployeeId.HasValue && await db.EmployeeEmergencyContacts.AnyAsync(c => c.EmployeeId == o.EmployeeId, ct);
        var login = await db.Users.Where(u => u.EmployeeId == o.EmployeeId && u.DeletedAt == null).Select(u => u.Email).SingleOrDefaultAsync(ct);
        var hasLogin = !string.IsNullOrWhiteSpace(login);
        var hasDependantsReviewed = o.DependantsReviewed || (o.EmployeeId.HasValue && await db.EmployeeDependents.AnyAsync(d => d.EmployeeId == o.EmployeeId && d.DeletedAt == null, ct));

        var today = await TodayAsync(ct);
        var itUsers = await db.UserRoles.Where(r => r.User.IsActive && r.User.DeletedAt == null && r.Role.IsActive && r.Role.DeletedAt == null
            && new[] { "IT_ADMIN", "IT_SUPPORT", "SYSTEM_DEVELOPER" }.Contains(r.Role.RoleCode) && r.ValidFrom <= today && (r.ValidUntil == null || r.ValidUntil >= today))
            .Select(r => r.UserId).Distinct().OrderBy(id => id).ToListAsync(ct);
        long? itUser = null;
        if (security != null) foreach (var user in itUsers) if (await security.UserAssignedAsync(user, ct, Company)) { itUser = user; break; }

        var stages = await db.Set<OnboardingStageDefinition>()
            .Where(s => (s.CompanyId == null || s.CompanyId == Company) && s.IsActive && s.DeletedAt == null)
            .OrderBy(s => s.Sequence)
            .ToListAsync(ct);

        if (!o.CurrentStageId.HasValue && stages.Count > 0)
        {
            o.CurrentStageId = stages.FirstOrDefault(s => !s.IsFinalStage)?.Id ?? stages[0].Id;
        }

        var templates = await db.Set<OnboardingTaskTemplate>()
            .Where(t => (t.CompanyId == null || t.CompanyId == Company) && t.IsActive && t.DeletedAt == null)
            .OrderBy(t => t.Sequence)
            .ToListAsync(ct);

        bool IsTaskAutoCompleted(string code) =>
            (code == "MAILBOX" && hasLogin)
            || (code == "BANK" && hasBank)
            || (code == "EMERGENCY" && hasEmergency)
            || (code == "DEPENDANTS" && hasDependantsReviewed);

        if (templates.Count > 0)
        {
            foreach (var tmpl in templates)
            {
                if (!await db.Set<OnboardingTask>().AnyAsync(t => t.OnboardingCaseId == o.Id && t.TaskCode == tmpl.TaskCode && t.DeletedAt == null, ct))
                {
                    var isIt = tmpl.OwnerRole == "IT" || tmpl.TaskCode == "MAILBOX";
                    var desc = tmpl.Description;
                    if (tmpl.TaskCode == "MAILBOX")
                        desc = "Company mailbox and HRMS login for " + (login ?? "the new hire") + ".";

                    var isAutoCompleted = IsTaskAutoCompleted(tmpl.TaskCode);
                    var taskStatus = isAutoCompleted ? completedStatus : pending;
                    var taskCompletedAt = isAutoCompleted ? (DateTimeOffset?)Now : null;

                    db.Add(new OnboardingTask
                    {
                        OnboardingCaseId = o.Id,
                        StageDefinitionId = tmpl.StageDefinitionId,
                        TaskCode = tmpl.TaskCode,
                        TaskName = tmpl.TaskCode == "ORIENTATION" ? "Orientation & onboarding tasks" : tmpl.TaskName,
                        Description = desc,
                        Category = tmpl.Category,
                        Sequence = tmpl.Sequence,
                        IsRequired = tmpl.IsRequired,
                        StatusId = taskStatus,
                        CompletedAt = taskCompletedAt,
                        AssignedToUserId = isIt ? itUser : o.AssignedHrUserId,
                        DueDate = o.StartDate.AddDays(tmpl.RelativeDueDays).ToDateTime(TimeOnly.MinValue),
                        CreatedAt = Now,
                        CreatedBy = Actor
                    });
                }
            }
        }
        else
        {
            var preStageId = stages.FirstOrDefault(s => s.StageCode == "PRE_BOARDING" || s.Sequence == 1)?.Id;
            var dayOneStageId = stages.FirstOrDefault(s => s.StageCode == "DAY_ONE" || s.Sequence == 2)?.Id ?? preStageId;
            var oriStageId = stages.FirstOrDefault(s => s.StageCode == "ORIENTATION" || s.Sequence == 3)?.Id ?? dayOneStageId;

            foreach (var (code, name, stageId, cat, seq) in new[]
            {
                ("MAILBOX", "Create company mailbox", preStageId, "IT", 1),
                ("ASSETS", "Issue equipment / review asset needs", preStageId, "IT", 2),
                ("CONTRACT", "Sign employment contract", preStageId, "HR", 3),
                ("BANK", "Collect bank details", dayOneStageId, "Finance", 1),
                ("EMERGENCY", "Collect emergency contacts", dayOneStageId, "HR", 2),
                ("DEPENDANTS", "Review dependants", dayOneStageId, "HR", 3),
                ("ORIENTATION", "Orientation & onboarding tasks", oriStageId, "HR", 1)
            })
            {
                if (!await db.Set<OnboardingTask>().AnyAsync(t => t.OnboardingCaseId == o.Id && t.TaskCode == code && t.DeletedAt == null, ct))
                {
                    var isAutoCompleted = IsTaskAutoCompleted(code);
                    var taskStatus = isAutoCompleted ? completedStatus : pending;
                    var taskCompletedAt = isAutoCompleted ? (DateTimeOffset?)Now : null;
                    db.Add(new OnboardingTask
                    {
                        OnboardingCaseId = o.Id,
                        StageDefinitionId = stageId,
                        TaskCode = code,
                        TaskName = name,
                        Category = cat,
                        Sequence = seq,
                        Description = code == "MAILBOX" ? "Company mailbox and HRMS login for " + (login ?? "the new hire") + "." : null,
                        IsRequired = true,
                        StatusId = taskStatus,
                        CompletedAt = taskCompletedAt,
                        AssignedToUserId = code == "MAILBOX" ? itUser : o.AssignedHrUserId,
                        DueDate = o.StartDate.ToDateTime(TimeOnly.MinValue),
                        CreatedAt = Now,
                        CreatedBy = Actor
                    });
                }
            }
        }
    }
    private async Task FulfilRequisitionAsync(long? id,CancellationToken ct)
    {
        if(!id.HasValue)return;
        var r=await db.Set<JobRequisition>().SingleAsync(x=>x.Id==id&&x.CompanyId==Company&&x.DeletedAt==null,ct);
        var hired=await db.Set<JobApplication>().CountAsync(a=>a.ConvertedEmployeeId!=null&&a.DeletedAt==null
            &&db.Set<JobVacancy>().Any(v=>v.Id==a.VacancyId&&v.RequisitionId==id&&v.CompanyId==Company),ct);
        if(hired>=r.Headcount){r.StatusId=await RefAsync("REQUISITION_STATUS","FULFILLED",ct);Stamp(r,false);}
    }
}
