namespace HrmsLogin.Services;

internal static class AppraisalEmail
{
    public const string AssignmentType = "AppraisalAssignment";
    public const string Prefix = "NOTIFICATION_KPI_APPRAISAL_";

    public static readonly (string Event, string Subject, string Message)[] Templates =
    [
        ("GOAL_DRAFT", "Prepare your appraisal goals", "Open My Appraisal to write and submit your goals."),
        ("GOALS_PENDING", "Review submitted appraisal goals", "Open Assigned to Me to agree to the goals or return them for changes."),
        ("SELF_ASSESSMENT", "Complete your self-assessment", "Open My Appraisal to complete and submit your self-assessment."),
        ("MANAGER_REVIEW", "Complete your appraisal review", "Open Assigned to Me to complete the reviewer assessment."),
        ("HR_REVIEW", "Finalize an appraisal", "Open Individual Appraisals to review and finalize the assessment."),
        ("FINALIZED", "Release an appraisal result", "Open Individual Appraisals to release the finalized result."),
        ("RELEASED", "View and acknowledge your appraisal result", "Open My Appraisal to read and acknowledge your released result."),
        ("RETURNED", "Appraisal returned for changes", "Open HRMS to review the requested amendment and resubmit your work."),
        ("REASSIGNED", "Appraisal assignment updated", "Open HRMS to check your newly assigned appraisal work."),
        ("UNASSIGNED", "Appraisal assignment removed", "This appraisal has been reassigned. You no longer need to act on it."),
        ("FEEDBACK_ASSIGNED", "Complete your assigned feedback review", "Open the 360° Feedback tab in Assigned to Me to complete your review."),
        ("FEEDBACK_REMINDER", "Reminder to complete your feedback review", "Your assigned feedback is still pending. Open Assigned to Me to complete it."),
        ("FEEDBACK_READY", "Feedback is ready for HR release", "Open the feedback round to prepare and release the employee summary."),
        ("FEEDBACK_RELEASED", "Your feedback summary is available", "Open My Appraisal to read your released feedback summary."),
        ("REMINDER", "Reminder to complete your appraisal action", "An appraisal action is still pending. Open HRMS to review the next step."),
    ];
}
