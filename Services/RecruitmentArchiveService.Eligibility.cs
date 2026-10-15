using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Services;

public sealed partial class RecruitmentArchiveService
{
    private sealed class ArchiveCandidate
    {
        public long Id{get;set;} public DateTimeOffset? ArchivedAt{get;set;} public string? Status{get;set;}
        public bool ParentClosed{get;set;} public bool PendingChildren{get;set;} public bool PendingOffer{get;set;}
        public bool PendingInterview{get;set;} public bool PendingPosting{get;set;} public bool MissingFeedback{get;set;}
        public bool FeedbackLocked{get;set;} public bool OnHold{get;set;} public bool Accepted{get;set;} public bool Converted{get;set;} public bool Completed{get;set;}
    }
    // One dependency query per list page, not one network round-trip for every row.
    // The same rules are used again inside the serializable archive transaction.
    public async Task<Dictionary<long,RecruitmentArchiveEligibility>> EligibilityBatchAsync(string section,long[] ids,CancellationToken ct)
    {
        if(ids.Length==0)return [];
        var company=security.Company;
        var apps=db.Set<JobApplication>().Where(x=>x.DeletedAt==null&&x.AppliedCompanyId==company);
        var closedApps=apps.Where(x=>db.ReferenceValues.Any(s=>s.Id==x.StatusId&&(s.ValueCode=="REJECTED"||s.ValueCode=="WITHDRAWN"||s.ValueCode=="HIRED"))).Select(x=>x.Id);
        var pendingOnboarding=db.Set<OnboardingCase>().Where(o=>o.DeletedAt==null&&(o.CompletedAt==null
            ||db.Set<OnboardingTask>().Any(t=>t.OnboardingCaseId==o.Id&&t.DeletedAt==null&&t.IsRequired&&t.CompletedAt==null))).Select(o=>o.ApplicationId);
        var pendingInterviews=db.Set<ApplicationInterview>().Where(i=>i.DeletedAt==null&&(db.ReferenceValues.Any(s=>s.Id==i.StatusId&&(s.ValueCode=="SCHEDULED"||s.ValueCode=="RESCHEDULED"))
            ||i.OnHoldAt!=null||db.ReferenceValues.Any(s=>s.Id==i.StatusId&&s.ValueCode=="COMPLETED")&&db.Set<ApplicationInterviewer>().Any(x=>x.InterviewId==i.Id&&x.DeletedAt==null&&x.WaivedAt==null
                &&!db.Set<InterviewFeedback>().Any(f=>f.InterviewId==i.Id&&f.InterviewerEmployeeId==x.InterviewerEmployeeId&&f.DeletedAt==null&&f.SubmittedAt!=null)))).Select(i=>i.ApplicationId);
        var pendingOffers=db.Set<JobOffer>().Where(o=>o.DeletedAt==null&&(db.ReferenceValues.Any(s=>s.Id==o.StatusId&&(s.ValueCode=="PENDING_APPROVAL"||s.ValueCode=="APPROVED"||s.ValueCode=="SENT"))
            ||(o.AcceptedAt!=null||db.ReferenceValues.Any(s=>s.Id==o.StatusId&&s.ValueCode=="ACCEPTED"))&&(!apps.Any(a=>a.Id==o.ApplicationId&&a.ConvertedEmployeeId!=null)||pendingOnboarding.Contains(o.ApplicationId)))).Select(o=>o.ApplicationId);
        var pendingApplications=apps.Where(a=>!closedApps.Contains(a.Id)||pendingOnboarding.Contains(a.Id)||pendingInterviews.Contains(a.Id)||pendingOffers.Contains(a.Id));
        var today=DateOnly.FromDateTime(DateTime.UtcNow);
        IQueryable<ArchiveCandidate> query=section switch
        {
            "requisitions"=>db.Set<JobRequisition>().Where(r=>ids.Contains(r.Id)&&r.CompanyId==company&&r.DeletedAt==null).Select(r=>new ArchiveCandidate{
                Id=r.Id,ArchivedAt=r.ArchivedAt,Status=db.ReferenceValues.Where(s=>s.Id==r.StatusId).Select(s=>s.ValueCode).FirstOrDefault(),
                PendingChildren=db.Set<JobVacancy>().Any(v=>v.RequisitionId==r.Id&&v.DeletedAt==null&&(db.ReferenceValues.Any(s=>s.Id==v.StatusId&&(s.ValueCode=="OPEN"||s.ValueCode=="DRAFT"))||pendingApplications.Any(a=>a.VacancyId==v.Id)))}),
            "job-vacancies"=>db.Set<JobVacancy>().Where(v=>ids.Contains(v.Id)&&v.CompanyId==company&&v.DeletedAt==null).Select(v=>new ArchiveCandidate{
                Id=v.Id,ArchivedAt=v.ArchivedAt,Status=db.ReferenceValues.Where(s=>s.Id==v.StatusId).Select(s=>s.ValueCode).FirstOrDefault(),PendingChildren=pendingApplications.Any(a=>a.VacancyId==v.Id),
                PendingPosting=db.Set<JobPosting>().Any(p=>p.VacancyId==v.Id&&p.DeletedAt==null&&p.Status=="ACTIVE"&&(p.ExpiryDate==null||p.ExpiryDate>=today))}),
            "candidates-applicants"=>apps.Where(a=>ids.Contains(a.Id)).Select(a=>new ArchiveCandidate{
                Id=a.Id,ArchivedAt=a.ArchivedAt,ParentClosed=closedApps.Contains(a.Id),PendingChildren=pendingOnboarding.Contains(a.Id),
                PendingOffer=pendingOffers.Contains(a.Id),PendingInterview=pendingInterviews.Contains(a.Id)}),
            "employee-fill-up-forms"=>db.Set<ApplicantFillUpForm>().Where(f=>ids.Contains(f.Id)&&f.DeletedAt==null&&apps.Any(a=>a.Id==f.ApplicationId)).Select(f=>new ArchiveCandidate{
                Id=f.Id,ArchivedAt=f.ArchivedAt,Status=f.Status,ParentClosed=closedApps.Contains(f.ApplicationId)}),
            "interviews"=>db.Set<ApplicationInterview>().Where(i=>ids.Contains(i.Id)&&i.DeletedAt==null&&apps.Any(a=>a.Id==i.ApplicationId)).Select(i=>new ArchiveCandidate{
                Id=i.Id,ArchivedAt=i.ArchivedAt,Status=db.ReferenceValues.Where(s=>s.Id==i.StatusId).Select(s=>s.ValueCode).FirstOrDefault(),ParentClosed=closedApps.Contains(i.ApplicationId),FeedbackLocked=i.FeedbackLockedAt!=null,
                OnHold=i.OnHoldAt!=null,MissingFeedback=db.Set<ApplicationInterviewer>().Any(x=>x.InterviewId==i.Id&&x.DeletedAt==null&&x.WaivedAt==null&&!db.Set<InterviewFeedback>().Any(f=>f.InterviewId==i.Id&&f.InterviewerEmployeeId==x.InterviewerEmployeeId&&f.DeletedAt==null&&f.SubmittedAt!=null))}),
            "job-offers"=>db.Set<JobOffer>().Where(o=>ids.Contains(o.Id)&&o.DeletedAt==null&&apps.Any(a=>a.Id==o.ApplicationId)).Select(o=>new ArchiveCandidate{
                Id=o.Id,ArchivedAt=o.ArchivedAt,Status=db.ReferenceValues.Where(s=>s.Id==o.StatusId).Select(s=>s.ValueCode).FirstOrDefault(),Accepted=o.AcceptedAt!=null,
                Converted=apps.Any(a=>a.Id==o.ApplicationId&&a.ConvertedEmployeeId!=null),PendingChildren=pendingOnboarding.Contains(o.ApplicationId)}),
            "recruitment-records"=>db.Set<OnboardingCase>().Where(o=>ids.Contains(o.Id)&&o.DeletedAt==null&&db.Employees.Any(e=>e.Id==o.EmployeeId&&e.CompanyId==company&&e.DeletedAt==null)).Select(o=>new ArchiveCandidate{
                Id=o.Id,ArchivedAt=o.ArchivedAt,Completed=o.CompletedAt!=null,PendingChildren=db.Set<OnboardingTask>().Any(t=>t.OnboardingCaseId==o.Id&&t.DeletedAt==null&&t.IsRequired&&t.CompletedAt==null)}),
            _=>throw new EmployeeRuleException("This record cannot be archived.")
        };
        return (await query.AsNoTracking().ToListAsync(ct)).ToDictionary(x=>x.Id,x=>Evaluate(section,x));
    }
    private static RecruitmentArchiveEligibility Evaluate(string section,ArchiveCandidate x)
    {
        string? reason=x.ArchivedAt!=null?"This record is already archived.":section switch
        {
            "requisitions" when x.Status is not ("DRAFT" or "APPROVED" or "FULFILLED" or "REJECTED" or "CANCELLED")=>"Complete or reject the outstanding approval before archiving.",
            "requisitions" when x.PendingChildren=>"A linked vacancy, application or onboarding still needs attention. Related records will not be archived automatically.",
            "job-vacancies" when x.Status is not ("DRAFT" or "CLOSED" or "CANCELLED")=>"Close or cancel the vacancy before archiving.",
            "job-vacancies" when x.PendingChildren=>"Linked applications or onboarding are still in progress.",
            "job-vacancies" when x.PendingPosting=>"Remove or expire active job postings first.",
            "candidates-applicants" when !x.ParentClosed=>"Finish screening, reject, withdraw, or complete hiring before archiving the application.",
            "candidates-applicants" when x.PendingChildren=>"The linked employee has outstanding onboarding work.",
            "candidates-applicants" when x.PendingOffer=>"Resolve the outstanding offer or complete its conversion and onboarding first.",
            "candidates-applicants" when x.PendingInterview=>"Cancel or finish outstanding interviews and interviewer feedback first.",
            "employee-fill-up-forms" when x.Status!="READY_FOR_INTERVIEW"&&!x.ParentClosed=>"The form still needs submission, correction, or HR review.",
            "interviews" when x.Status is not ("COMPLETED" or "CANCELLED" or "NO_SHOW")=>"Finish, cancel, or record the interview as a no-show before archiving.",
            "interviews" when x.OnHold=>"Resume and resolve the interview hold before archiving.",
            "interviews" when x.Status=="COMPLETED"&&x.MissingFeedback=>"Complete the outstanding interviewer feedback first.",
            "interviews" when x.Status=="COMPLETED"&&!x.FeedbackLocked&&!x.ParentClosed=>"Feedback or the hiring decision is still pending.",
            "job-offers" when x.Status is not ("DRAFT" or "RETURNED_FOR_REVISION" or "REJECTED" or "DECLINED" or "EXPIRED" or "ACCEPTED")=>"Resolve offer approval or the candidate response first.",
            "job-offers" when (x.Accepted||x.Status=="ACCEPTED")&&(!x.Converted||x.PendingChildren)=>"Complete employee conversion and onboarding before archiving an accepted offer.",
            "recruitment-records" when !x.Completed||x.PendingChildren=>"Complete onboarding and all required tasks first.",
            _=>null
        };
        return new(reason==null,reason);
    }
}
