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
        string? offerApprover = null)
    {
        var appStatus = (applicationStatus ?? "").Trim().ToUpperInvariant();
        var formStatus = (preHireFormStatus ?? "").Trim().ToUpperInvariant();
        var offStatus = (offerStatus ?? "").Trim().ToUpperInvariant();

        if (appStatus is "REJECTED")
            return new NextStepInfo("Archived", "Candidate rejected");
        if (appStatus is "WITHDRAWN")
            return new NextStepInfo("Archived", "Candidate withdrew");
        if (appStatus is "HIRED")
            return new NextStepInfo("Onboarding", "Active onboarding case");

        // Offer stage
        if (!string.IsNullOrEmpty(offStatus) && offStatus is not "REJECTED" and not "DECLINED" and not "EXPIRED")
        {
            if (offStatus == "ACCEPTED")
                return new NextStepInfo("Offers", "Candidate accepted · Convert to employee");
            if (offStatus == "SENT")
                return new NextStepInfo("Offers", "Offer sent · Awaiting candidate response");
            if (offStatus is "PENDING_APPROVAL" or "DRAFT" or "RETURNED_FOR_REVISION")
            {
                var stepText = offerTotalSteps > 0 ? $"Step {offerStep} of {offerTotalSteps}" : "Pending approval";
                var who = !string.IsNullOrWhiteSpace(offerApprover) ? $"waiting on {offerApprover}" : "under review";
                return new NextStepInfo("Offers", $"Offer {stepText} ({who})", offerApprover);
            }
            if (offStatus == "APPROVED")
                return new NextStepInfo("Offers", "Offer approved · Send offer to candidate");
        }

        // Interview stage
        if (appStatus is "INTERVIEW" || interviewCount > 0)
        {
            if (requiredScorecards > 0 && completedScorecards < requiredScorecards)
                return new NextStepInfo("Interviews", $"Awaiting scorecards ({completedScorecards}/{requiredScorecards} received)");
            if (requiredScorecards > 0 && completedScorecards >= requiredScorecards)
                return new NextStepInfo("Interviews", $"All {completedScorecards} scorecards received · Record hiring decision");
            return new NextStepInfo("Interviews", "Interview round in progress");
        }

        // Pre-hire / Fill-up form stage
        if (formStatus is "FORM_INVITED" or "SUBMITTED" || appStatus is "SHORTLISTED" or "READY_FOR_INTERVIEW")
        {
            if (formStatus == "SUBMITTED")
                return new NextStepInfo("Pre-Hire Form", "Pre-hire form submitted · Review details");
            if (fillUpExpiresAt.HasValue)
            {
                var remaining = fillUpExpiresAt.Value - DateTimeOffset.UtcNow;
                var expiryText = remaining.TotalHours <= 0 ? "Expired" : $"{Math.Max(1, (int)remaining.TotalDays)}d remaining";
                return new NextStepInfo("Pre-Hire Form", $"Fill-up form pending ({expiryText})");
            }
            if (appStatus == "READY_FOR_INTERVIEW")
                return new NextStepInfo("Candidates", "Ready for interview · Schedule round 1");
            return new NextStepInfo("Pre-Hire Form", "Fill-up form invited");
        }

        // Screening / New
        if (appStatus is "NEW")
            return new NextStepInfo("Screening", "New application · Review resume & profile");

        return new NextStepInfo("Screening", "Candidate screening in progress");
    }

    public static NextStepInfo ForVacancy(
        string? requisitionNumber,
        int applicantCount,
        int activePostingsCount,
        string? vacancyStatus)
    {
        var status = (vacancyStatus ?? "").Trim().ToUpperInvariant();
        var req = !string.IsNullOrWhiteSpace(requisitionNumber) ? $"Req {requisitionNumber} · " : "";
        var apps = $"{applicantCount} applicant{(applicantCount == 1 ? "" : "s")}";
        var posts = activePostingsCount > 0 ? $" · {activePostingsCount} active posting{(activePostingsCount == 1 ? "" : "s")}" : "";

        if (status is "CLOSED" or "CANCELLED")
            return new NextStepInfo("Vacancies", $"{req}{apps}{posts} (Closed)");
        if (status is "DRAFT")
            return new NextStepInfo("Vacancies", $"{req}Draft vacancy · Publish posting to start receiving applicants");

        return new NextStepInfo("Vacancies", $"{req}{apps}{posts}");
    }

    public static NextStepInfo ForOffer(
        string? offerStatus,
        int approvalStep,
        int approvalTotalSteps,
        string? approverName,
        string? emailDeliveryStatus = null,
        string? candidateResponse = null)
    {
        var status = (offerStatus ?? "").Trim().ToUpperInvariant();
        if (status == "DRAFT")
            return new NextStepInfo("Offers", "Draft offer · Submit for approval");
        if (status is "PENDING_APPROVAL" or "RETURNED_FOR_REVISION")
        {
            var stepText = approvalTotalSteps > 0 ? $"Step {approvalStep} of {approvalTotalSteps}" : "Pending approval";
            var waiting = !string.IsNullOrWhiteSpace(approverName) ? $"waiting on {approverName}" : "under review";
            return new NextStepInfo("Offers", $"Approval {stepText} ({waiting})", approverName);
        }
        if (status == "APPROVED")
            return new NextStepInfo("Offers", "Offer approved · Ready to send to candidate");
        if (status == "SENT")
        {
            var delivery = !string.IsNullOrWhiteSpace(emailDeliveryStatus) ? $"Email {emailDeliveryStatus.ToLowerInvariant()} · " : "";
            return new NextStepInfo("Offers", $"{delivery}Awaiting candidate response");
        }
        if (status == "ACCEPTED")
            return new NextStepInfo("Offers", "Candidate accepted · Convert to employee");
        if (status == "DECLINED")
            return new NextStepInfo("Offers", "Candidate declined offer");
        if (status == "REJECTED")
            return new NextStepInfo("Offers", "Offer rejected");

        return new NextStepInfo("Offers", "Offer processing");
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
            return new NextStepInfo("Requisitions", "Draft requisition · Submit for HR review");
        if (status == "PENDING_HR_REVIEW")
        {
            var who = !string.IsNullOrWhiteSpace(hrReviewer) ? $"waiting on {hrReviewer}" : "assigned reviewer";
            return new NextStepInfo("Requisitions", $"Pending HR review ({who})", hrReviewer);
        }
        if (status is "PENDING_APPROVAL" or "PENDING_MANAGEMENT")
        {
            var step = approvalTotalSteps > 0 ? $"Step {approvalStep} of {approvalTotalSteps}" : "Management review";
            var who = !string.IsNullOrWhiteSpace(approverName) ? $"waiting on {approverName}" : "approver";
            return new NextStepInfo("Requisitions", $"Pending approval: {step} ({who})", approverName);
        }
        if (status == "RETURNED")
            return new NextStepInfo("Requisitions", "Returned for changes · Update and resubmit");
        if (status == "APPROVED")
            return new NextStepInfo("Requisitions", "Approved · Ready to create vacancy");
        if (status == "FULFILLED")
            return new NextStepInfo("Requisitions", "Requisition fulfilled");
        if (status is "REJECTED" or "CANCELLED")
            return new NextStepInfo("Requisitions", "Requisition closed");

        return new NextStepInfo("Requisitions", "Requisition in review");
    }

    public static NextStepInfo ForInterview(
        int round,
        DateTime? interviewDate,
        string? interviewerNames,
        string? interviewStatus,
        int completedScorecards = 0,
        int totalScorecards = 0)
    {
        var status = (interviewStatus ?? "").Trim().ToUpperInvariant();
        if (status == "PENDING_SLOT_SELECTION")
            return new NextStepInfo("Interviews", "Awaiting candidate slot selection");
        if (status == "SCHEDULED")
        {
            var dateStr = interviewDate.HasValue ? interviewDate.Value.ToString("d MMM HH:mm") : "Date pending";
            var withWho = !string.IsNullOrWhiteSpace(interviewerNames) ? $" with {interviewerNames}" : "";
            return new NextStepInfo("Interviews", $"Round {round} scheduled for {dateStr}{withWho}", interviewerNames);
        }
        if (status == "COMPLETED")
        {
            if (totalScorecards > 0)
                return new NextStepInfo("Interviews", $"{completedScorecards} of {totalScorecards} scorecards submitted");
            return new NextStepInfo("Interviews", "Interview completed · Submit scorecards");
        }
        if (status == "RESCHEDULED")
            return new NextStepInfo("Interviews", "Interview rescheduled · Verify attendance");
        if (status == "NO_SHOW")
            return new NextStepInfo("Interviews", "Candidate no-show · Follow up or reject");

        return new NextStepInfo("Interviews", $"Round {round} interview");
    }
}
