using HrmsLogin.Services.Localization;
namespace HrmsLogin.Services;

public sealed record NextStepInfo(string Stage, string NextStep, string? AssigneeOrDue = null);

public static class RecruitmentNextStep
{
    public static NextStepInfo ForCandidate(
        string? applicationStatus,
        string? preHireFormStatus = null,
        DateTimeOffset? fillUpExpiresAt = null,
        int interviewCount = 0,
        int completedScorecards = 0,
        int requiredScorecards = 0,
        string? offerStatus = null,
        int offerStep = 1,
        int offerTotalSteps = 1,
        string? offerApprover = null,
        bool preHireFormSubmitted = false,
        bool isConverted = false)
    {
        var appStatus = (applicationStatus ?? "").Trim().ToUpperInvariant();
        var formStatus = (preHireFormStatus ?? "").Trim().ToUpperInvariant();
        var offStatus = (offerStatus ?? "").Trim().ToUpperInvariant();

        if (appStatus is "REJECTED")
            return new NextStepInfo("Archived", Loc.T("Candidate rejected"));
        if (appStatus is "WITHDRAWN")
            return new NextStepInfo("Archived", Loc.T("Candidate withdrew"));
        if (appStatus is "HIRED" || isConverted)
            return new NextStepInfo("Hired", Loc.T("Converted to employee"));
        if(appStatus=="ON_HOLD") return new("Screening",Loc.T("Application on hold · Review before resuming"));
        if(appStatus=="INVITED") return new("Screening",Loc.T("Application invited · Awaiting candidate submission"));

        // Offer stage
        if (appStatus is "OFFER" || (!string.IsNullOrEmpty(offStatus) && offStatus is not "REJECTED" and not "DECLINED" and not "EXPIRED"))
        {
            return ForOffer(offStatus,offerStep,offerTotalSteps,offerApprover,preHireFormSubmitted:preHireFormSubmitted,isConverted:isConverted);
        }

        // Interview stage
        if (appStatus is "INTERVIEW" || (interviewCount > 0 && appStatus is not "OFFER" and not "HIRED" and not "REJECTED" and not "WITHDRAWN"))
        {
            if (requiredScorecards > 0 && completedScorecards < requiredScorecards)
                return new NextStepInfo("Interviews", Loc.T("Awaiting scorecards ({0}/{1} received)", completedScorecards, requiredScorecards));
            if (requiredScorecards > 0 && completedScorecards >= requiredScorecards)
                return new NextStepInfo("Interviews", Loc.T("All {0} scorecards received · Record hiring decision", completedScorecards));
            return new NextStepInfo("Interviews", Loc.T("Interview round in progress"));
        }

        // Pre-hire / Fill-up form stage
        if (formStatus is "FORM_INVITED" or "FILLUP_INVITED" or "FILLUP_IN_PROGRESS" or "SUBMITTED" or "FILLUP_SUBMITTED" or "FILLUP_CORRECTION_REQUIRED" || appStatus is "SHORTLISTED" or "READY_FOR_INTERVIEW")
        {
            if (formStatus is "SUBMITTED" or "FILLUP_SUBMITTED")
                return new NextStepInfo("Pre-interview questionnaire", Loc.T("Questionnaire submitted · Review details"));
            if (formStatus == "FILLUP_CORRECTION_REQUIRED")
                return new NextStepInfo("Pre-interview questionnaire", Loc.T("Correction requested · Awaiting candidate"));
            if(formStatus=="EXPIRED")return new("Pre-interview questionnaire",Loc.T("Questionnaire expired · Send a new invitation"));
            if (fillUpExpiresAt.HasValue)
            {
                var remaining = fillUpExpiresAt.Value - DateTimeOffset.UtcNow;
                var expiryText = remaining.TotalHours <= 0 ? Loc.T("Expired") : Loc.T("{0}d remaining", Math.Max(1, (int)remaining.TotalDays));
                return new NextStepInfo("Pre-interview questionnaire", Loc.T("Questionnaire pending ({0})", expiryText));
            }
            if (formStatus is "FORM_INVITED" or "FILLUP_INVITED" or "FILLUP_IN_PROGRESS")
                return new NextStepInfo("Pre-interview questionnaire", Loc.T("Questionnaire invited · Awaiting candidate"));
            if (appStatus == "READY_FOR_INTERVIEW")
                return new NextStepInfo("Ready for Interview", Loc.T("Ready for interview · Schedule round 1"));
            if (appStatus == "SHORTLISTED")
                return new NextStepInfo("Shortlisted", Loc.T("Shortlisted · Send pre-interview questionnaire"));
            return new NextStepInfo("Pre-interview questionnaire", Loc.T("Questionnaire pending"));
        }

        // Screening / New
        if (appStatus is "NEW")
            return new NextStepInfo("Screening", Loc.T("New application · Review resume & profile"));

        return new NextStepInfo("Screening", Loc.T("Candidate screening in progress"));
    }

    public static NextStepInfo ForVacancy(
        string? requisitionNumber,
        int applicantCount,
        int activePostingsCount,
        string? vacancyStatus)
    {
        var status = (vacancyStatus ?? "").Trim().ToUpperInvariant();
        var req = !string.IsNullOrWhiteSpace(requisitionNumber) ? Loc.T("Req {0}", requisitionNumber) + " · " : "";
        var apps = applicantCount == 1 ? Loc.T("{0} applicant", applicantCount) : Loc.T("{0} applicants", applicantCount);
        var posts = activePostingsCount > 0 ? " · " + (activePostingsCount == 1 ? Loc.T("{0} active posting", activePostingsCount) : Loc.T("{0} active postings", activePostingsCount)) : "";

        if (status is "CLOSED" or "CANCELLED")
            return new NextStepInfo("Vacancies", $"{req}{apps}{posts} ({Loc.T("Closed")})");
        if (status is "DRAFT")
            return new NextStepInfo("Vacancies", req + Loc.T("Draft vacancy · Publish posting to start receiving applicants"));

        return new NextStepInfo("Vacancies", $"{req}{apps}{posts}");
    }

    public static NextStepInfo ForOffer(
        string? offerStatus,
        int approvalStep,
        int approvalTotalSteps,
        string? approverName,
        string? emailDeliveryStatus = null,
        string? candidateResponse = null,
        bool preHireFormSubmitted = false,
        bool isConverted = false)
    {
        var status = (offerStatus ?? "").Trim().ToUpperInvariant();
        if (isConverted || status is "CONVERTED" or "OFFER_CONVERTED")
            return new NextStepInfo("Offers", Loc.T("Converted to employee"));
        if(status.Length==0)return new("Offers",Loc.T("Hiring decision: Offer · Prepare job offer"));
        if (status == "DRAFT")
            return new NextStepInfo("Offers", Loc.T("Draft offer · Submit for approval"));
        if(status=="RETURNED_FOR_REVISION") return new("Offers",Loc.T("Returned for revision · Update and resubmit offer"));
        if (status == "PENDING_APPROVAL")
        {
            var stepText = approvalTotalSteps switch
            {
                1 => Loc.T("Step {0} of {1}", 1, 1),
                > 1 => Loc.T("Step {0} of {1}", approvalStep, approvalTotalSteps),
                _ => Loc.T("Pending approval")
            };
            var waiting = !string.IsNullOrWhiteSpace(approverName) ? Loc.T("waiting on {0}", approverName) : Loc.T("under review");
            return new NextStepInfo("Offers", Loc.T("Approval {0} ({1})", stepText, waiting), approverName);
        }
        if (status == "APPROVED")
            return new NextStepInfo("Offers", Loc.T("Offer approved · Ready to send to candidate"));
        if (status == "SENT")
        {
            var delivery = !string.IsNullOrWhiteSpace(emailDeliveryStatus) ? Loc.T("Email {0}", Loc.T(emailDeliveryStatus.ToLowerInvariant())) + " · " : "";
            return new NextStepInfo("Offers", delivery + Loc.T("Awaiting candidate response"));
        }
        if (status == "ACCEPTED")
        {
            if (preHireFormSubmitted)
                return new NextStepInfo("Offers", Loc.T("Pre-employment information complete · Convert to employee"));
            return new NextStepInfo("Offers", Loc.T("Offer accepted · Complete or review pre-employment information"));
        }
        if (status == "DECLINED")
            return new NextStepInfo("Offers", Loc.T("Candidate declined · Review and prepare a replacement offer if appropriate"));
        if (status == "REJECTED")
            return new NextStepInfo("Offers", Loc.T("Offer rejected · Review and prepare a replacement offer if appropriate"));
        if(status=="EXPIRED") return new("Offers",Loc.T("Offer expired · Review and prepare a replacement offer if appropriate"));

        return new NextStepInfo("Offers", Loc.T("Offer processing"));
    }

    public static NextStepInfo ForRequisition(
        string? requisitionStatus,
        string? hrReviewer,
        int approvalStep,
        int approvalTotalSteps,
        string? approverName)
    {
        var status = (requisitionStatus ?? "").Trim().ToUpperInvariant();
        if (status == "DRAFT")
            return new NextStepInfo("Requisitions", Loc.T("Draft requisition · Submit for HR review"));
        if (status == "PENDING_HR_REVIEW")
        {
            var who = !string.IsNullOrWhiteSpace(hrReviewer) ? Loc.T("waiting on {0}", hrReviewer) : Loc.T("assigned reviewer");
            return new NextStepInfo("Requisitions", Loc.T("Pending HR review ({0})", who), hrReviewer);
        }
        if (status is "PENDING_APPROVAL" or "PENDING_MANAGEMENT")
        {
            var step = approvalTotalSteps > 0 ? Loc.T("Step {0} of {1}", approvalStep, approvalTotalSteps) : Loc.T("Management review");
            var who = !string.IsNullOrWhiteSpace(approverName) ? Loc.T("waiting on {0}", approverName) : Loc.T("approver");
            return new NextStepInfo("Requisitions", Loc.T("Pending approval: {0} ({1})", step, who), approverName);
        }
        if (status == "RETURNED")
            return new NextStepInfo("Requisitions", Loc.T("Returned for changes · Update and resubmit"));
        if (status == "APPROVED")
            return new NextStepInfo("Requisitions", Loc.T("Approved · Ready to create vacancy"));
        if (status == "FULFILLED")
            return new NextStepInfo("Requisitions", Loc.T("Requisition fulfilled"));
        if (status is "REJECTED" or "CANCELLED")
            return new NextStepInfo("Requisitions", Loc.T("Requisition closed"));

        return new NextStepInfo("Requisitions", Loc.T("Requisition in review"));
    }

    public static NextStepInfo ForInterview(
        int round,
        DateTime? interviewDate,
        string? interviewerNames,
        string? interviewStatus,
        int completedScorecards = 0,
        int totalScorecards = 0,
        bool decisionRecorded = false,
        bool isOnHold = false,
        string? decisionOutcome = null)
    {
        var status = (interviewStatus ?? "").Trim().ToUpperInvariant();
        if (isOnHold)
            return new NextStepInfo("Interviews", Loc.T("Decision on hold · Resume in Review & Hiring Decision"));
        if (status == "PENDING_SLOT_SELECTION")
            return new NextStepInfo("Interviews", Loc.T("Awaiting candidate slot selection"));
        if (status == "COMPLETED")
        {
            if (decisionRecorded)
            {
                var scorePart = totalScorecards > 0 ? Loc.T("{0} of {1} scorecards", completedScorecards, totalScorecards) + " · " : "";
                var outcomePart = !string.IsNullOrWhiteSpace(decisionOutcome) ? Loc.T("Decision: {0}", decisionOutcome) : Loc.T("Hiring decision recorded");
                return new NextStepInfo("Interviews", $"{scorePart}{outcomePart}");
            }
            if (totalScorecards > 0 && completedScorecards < totalScorecards)
                return new NextStepInfo("Interviews", Loc.T("Awaiting scorecards ({0} of {1} submitted)", completedScorecards, totalScorecards));
            if (totalScorecards > 0)
                return new NextStepInfo("Interviews", Loc.T("{0} of {1} scorecards submitted · Awaiting hiring decision", completedScorecards, totalScorecards));
            return new NextStepInfo("Interviews", Loc.T("Interview completed · Awaiting hiring decision"));
        }
        if (status is "SCHEDULED" or "RESCHEDULED")
        {
            if (interviewDate.HasValue && interviewDate.Value <= DateTime.UtcNow)
            {
                if (totalScorecards > 0 && completedScorecards >= totalScorecards && !decisionRecorded)
                    return new NextStepInfo("Interviews", Loc.T("{0} of {1} scorecards submitted · Awaiting hiring decision", completedScorecards, totalScorecards));
                return new NextStepInfo("Interviews", totalScorecards > 0
                    ? Loc.T("Interview started · Submit scorecard ({0} of {1})", completedScorecards, totalScorecards)
                    : Loc.T("Interview started · Submit scorecard"));
            }
            if (status == "RESCHEDULED")
                return new NextStepInfo("Interviews", Loc.T("Interview rescheduled · Verify attendance"));
            var dateStr = interviewDate.HasValue ? interviewDate.Value.ToString("d MMM HH:mm") : Loc.T("Date pending");
            var withWho = !string.IsNullOrWhiteSpace(interviewerNames) ? " " + Loc.T("with {0}", interviewerNames) : "";
            return new NextStepInfo("Interviews", Loc.T("Round {0} scheduled for {1}", round, dateStr) + withWho, interviewerNames);
        }
        if (status == "NO_SHOW")
            return new NextStepInfo("Interviews", Loc.T("Candidate no-show · Follow up or reject"));

        return new NextStepInfo("Interviews", Loc.T("Round {0} interview", round));
    }
}
