using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed partial class RecruitmentService
{
    public Task<bool> ScreenApplicationAsync(ScreeningActionInput input,CancellationToken ct)=>lifecycle.TransactionAsync(async()=>
    {
        if(security!=null)await security.RequireAsync("edit", ct, RecruitmentModuleSlugs.Candidates);
        var application=await ApplicationAsync(input.ApplicationId,ct);
        Version(application,input.RowVersion);
        if(application.ConvertedEmployeeId.HasValue)throw new EmployeeRuleException(Loc.T("This application has already been converted to an employee."));
        var current=await CodeAsync(application.StatusId,ct);
        var action=(input.Action??"").Trim().ToUpperInvariant();
        if(action=="ASSESS")
        {
            if(RecruitmentRules.IsClosed(current)||current is "INVITED" or "INTERVIEW" or "OFFER")
                throw new EmployeeRuleException(Loc.T("A screening assessment is unavailable at this stage."));
            if(new[]{input.OverallRating,input.QualificationMatch,input.ExperienceMatch,input.SalaryCompatibility,input.AvailabilityAssessment}.Any(score=>score is <1 or >5))
                throw new EmployeeRuleException(Loc.T("Use a rating from 1 to 5 for every assessment category."));
            if(string.IsNullOrWhiteSpace(input.Recommendation))throw new EmployeeRuleException(Loc.T("Choose a screening recommendation."));
            var recommendation=input.Recommendation.Trim().ToUpperInvariant();
            if(recommendation is not ("SHORTLIST" or "HOLD" or "REJECT" or "CONTINUE_SCREENING"))
                throw new EmployeeRuleException(Loc.T("Choose a valid screening recommendation."));
            var actor=Actor??throw new EmployeeRuleException(Loc.T("Sign in again before recording an assessment."));
            db.Add(new ApplicationScreeningAssessment{ApplicationId=application.Id,OverallRating=input.OverallRating,
                QualificationMatch=input.QualificationMatch,ExperienceMatch=input.ExperienceMatch,
                SalaryCompatibility=input.SalaryCompatibility,AvailabilityAssessment=input.AvailabilityAssessment,
                Strengths=input.Strengths,Concerns=input.Concerns,InternalComments=input.InternalComments,
                Recommendation=recommendation,AssessedByUserId=actor,AssessedAt=Now,CreatedAt=Now,CreatedBy=actor});
            audit.Record("Application screening",AuditAction.Create,application.Id,"Screening assessment recorded.",
                new{companyId=Company,applicationId=application.Id,overallRating=input.OverallRating,recommendation});
            return true;
        }
        var target=action switch
        {
            "START_SCREENING"=>"SCREENING",
            "SHORTLIST"=>"SHORTLISTED",
            "HOLD"=>"ON_HOLD",
            "REJECT"=>"REJECTED",
            "WITHDRAW"=>"WITHDRAWN",
            "REOPEN"=>"SCREENING",
            _=>throw new EmployeeRuleException(Loc.T("Choose a valid screening action."))
        };
        await MoveApplicationAsync(application,target,input.Reason,ct,action=="REOPEN");
        if(action=="REJECT"&&input.SendCandidateEmail&&messaging!=null)
        {
            var email=await db.Set<ApplicantPersonalDetail>().Where(p=>p.ApplicationId==application.Id&&p.DeletedAt==null).Select(p=>p.PersonalEmail).SingleOrDefaultAsync(ct);
            if(!string.IsNullOrWhiteSpace(email))await messaging.QueueAsync(Company,application.Id,"APPLICATION_REJECTED","screen-reject:"+application.Id,
                new(email,"Update on your job application","Thank you for your interest and the time you invested in your application. After careful consideration, we will not be progressing your application for this role. We wish you every success in your job search."),ct);
        }
        return true;
    },ct);
}
