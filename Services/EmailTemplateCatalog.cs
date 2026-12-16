using System.Text.RegularExpressions;

namespace HrmsLogin.Services;

public sealed record EmailTemplateDefinition(
    string Code,
    string Group,
    string Name,
    string Subject,
    string Body,
    string[] Required
)
{
    public string[] Variables =>
        EmailTemplateCatalog.Tokens(Subject + "\n" + Body).Distinct().ToArray();
}

/// <summary>Only server-defined message kinds/placeholders. Never executes template code or expressions.</summary>
public static class EmailTemplateCatalog
{
    public static readonly Regex Token = new(
        @"\{\{([A-Za-z][A-Za-z0-9]*)\}\}",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100)
    );

    public static IEnumerable<string> Tokens(string text) =>
        Token.Matches(text).Select(m => m.Groups[1].Value);

    public static EmailTemplateDefinition Find(string code) =>
        All.SingleOrDefault(x => x.Code == code)
        ?? throw new ArgumentException("Unknown email template.");

    public static IReadOnlyList<EmailTemplateDefinition> All { get; } = Build();

    public static string RecruitmentKey(string code, bool internalRecipient = false) =>
        code switch
        {
            "OFFER" => "OFFER_INVITATION",
            "APPLICATION_RECEIVED" when internalRecipient => "APPLICATION_RECEIVED_HR",
            _ => code,
        };

    public static string NotificationKey(string category, bool reminder) =>
        "NOTIFICATION_"
        + (
            new[] { "recruitment", "leave", "payroll", "assets", "appraisal" }.Contains(category)
                ? category.ToUpperInvariant()
                : "GENERAL"
        )
        + (reminder ? "_REMINDER" : "_UPDATE");

    private static IReadOnlyList<EmailTemplateDefinition> Build()
    {
        var list = new List<EmailTemplateDefinition>();
        void Add(
            string code,
            string group,
            string name,
            string subject,
            string body,
            params string[] required
        ) => list.Add(new(code, group, name, subject, body, required));
        Add(
            "PASSWORD_RESET",
            "Account security",
            "Reset password",
            "Reset your HRMS password",
            "Use this private link to reset your HRMS password (valid for 60 minutes):\n{{ActionLink}}\n\nIf you did not request this, ignore this message.",
            "ActionLink"
        );
        Add(
            "PASSWORD_SETUP",
            "Account security",
            "Set up first password",
            "Set up your HRMS password",
            "Your HRMS account has been created.\nYour sign-in email is {{LoginEmail}}.\n\nSet your password using this private link (valid for 48 hours):\n{{ActionLink}}\n\nIf you were not expecting this message, you can ignore it.",
            "ActionLink",
            "LoginEmail"
        );
        Add(
            "APPLICATION",
            "Recruitment",
            "Application invitation",
            "Complete your job application",
            "Hello {{CandidateName}},\n\nPlease use your private link to complete your details:\n{{ActionLink}}\n\nThis link expires in {{ExpiryDays}} days. Do not forward it. Contact HR if you did not expect this message.",
            "ActionLink",
            "ExpiryDays"
        );
        Add(
            "FILLUP",
            "Recruitment",
            "Pre-interview questionnaire",
            "Complete your pre-interview questionnaire",
            "Hello {{CandidateName}},\n\nPlease use your private link to complete or correct your pre-interview questionnaire (your application details are already on file):\n{{ActionLink}}\n\nThis link expires in {{ExpiryDays}} days. Do not forward it. Contact HR if you did not expect this message.",
            "ActionLink",
            "ExpiryDays"
        );
        Add(
            "PREHIRE",
            "Onboarding",
            "Pre-employment details",
            "Complete your pre-employment details",
            "Hello {{CandidateName}},\n\nPlease use your private link to complete your pre-employment details:\n{{ActionLink}}\n\nThis link expires in {{ExpiryDays}} days. Do not forward it. Contact HR if you did not expect this message.",
            "ActionLink",
            "ExpiryDays"
        );
        Add(
            "OFFER_INVITATION",
            "Recruitment",
            "Offer review invitation",
            "Employment Offer · {{PositionTitle}} at {{CompanyName}}",
            "Hello {{CandidateName}},\n\nWe are pleased to extend an employment offer for the position of {{PositionTitle}} at {{CompanyName}}.\n\nPlease use your private link to review and respond to your offer:\n{{ActionLink}}\n\nThis link expires on {{LinkExpiryDate}}. Do not forward it. Contact HR if you did not expect this message.",
            "ActionLink",
            "LinkExpiryDate"
        );
        Add(
            "OFFER_LETTER",
            "Recruitment",
            "Approved offer delivery",
            "Employment Offer · {{PositionTitle}} at {{CompanyName}} ({{OfferNo}})",
            "Dear {{CandidateName}},\n\nWe are pleased to extend an offer of employment for the position of {{PositionTitle}} at {{CompanyName}} (Reference: {{OfferNo}}). Your formal Offer Letter PDF is attached to this email.\n\n**Key Offer Summary**\n- Position: {{PositionTitle}}\n- Employing Company: {{CompanyName}}\n- Basic Salary: {{Salary}}\n- Probation Period: {{Probation}}\n- Proposed Start Date: {{StartDate}}\n- Offer Expiry Date: {{ExpiryDate}}\n\nPlease use your secure link below to review the offer letter, download and sign the PDF (if accepting), and submit your **Accept** or **Decline** response:\n{{ActionLink}}\n\nThis private link expires on {{LinkExpiryDate}}. Please do not forward it.\n\nBest regards,\nHR & Recruitment Team\n{{CompanyName}}",
            "ActionLink",
            "Salary",
            "OfferNo",
            "StartDate",
            "ExpiryDate",
            "LinkExpiryDate"
        );
        Add(
            "OFFER_SIGNED_REUPLOAD",
            "Recruitment",
            "Signed offer re-upload request",
            "Action Required: Re-upload Signed Offer Letter · {{PositionTitle}} at {{CompanyName}} ({{OfferNo}})",
            "Dear {{CandidateName}},\n\nThank you for accepting our employment offer for {{PositionTitle}} at {{CompanyName}} (Reference: {{OfferNo}}).\n\nOur HR team needs a clearer or complete signed copy of your Offer Letter PDF:\n- Note from HR: {{HrNote}}\n\nPlease open your private link below to download the formal offer letter if needed and upload your signed PDF:\n{{ActionLink}}\n\nThis private link expires on {{LinkExpiryDate}}. Please do not forward it.\n\nBest regards,\nHR & Recruitment Team\n{{CompanyName}}",
            "ActionLink",
            "OfferNo"
        );
        Add(
            "OFFER_ACCEPTED_CONFIRMATION",
            "Recruitment",
            "Offer accepted confirmation · candidate",
            "Offer Acceptance Confirmed · {{PositionTitle}} at {{CompanyName}} ({{OfferNo}})",
            "Dear {{CandidateName}},\n\nThank you for accepting our offer of employment for the position of {{PositionTitle}} at {{CompanyName}} (Offer Reference: {{OfferNo}}). Your acceptance has been officially recorded.\n\n**Offer Summary**\n- Position: {{PositionTitle}}\n- Employing Company: {{CompanyName}}\n- Offer Reference: {{OfferNo}}\n- Proposed Start Date: {{StartDate}}\n\n**What the HR Team Will Do Next**\n- **1. Review & Verification:** Our HR team will review your accepted offer together with your submitted personal, statutory, bank, emergency contact and supporting details, and will reach out if any information needs to be completed or updated.\n- **2. Employee Profile & Account Setup:** Once verification is complete, HR will create your employee profile, set up your official company email account, and send your company email login steps to your personal email (followed by your HRMS portal password setup link sent to your new company email).\n- **3. Onboarding & First-Day Preparation:** Ahead of your proposed start date ({{StartDate}}), HR will prepare your onboarding arrangements and share your Day 1 reporting details.\n\nIf you have any questions before your start date, please contact our HR & Recruitment Team.\n\nBest regards,\nHR & Recruitment Team\n{{CompanyName}}"
        );
        Add(
            "FILLUP_RECEIVED",
            "Recruitment",
            "Questionnaire received",
            "Thank you for completing your information",
            "Dear {{CandidateName}},\n\nThank you for completing and submitting your employee fill-up form for application {{ApplicationNo}} with {{CompanyName}}.\n\nOur recruitment team has received your information and will be in touch with the next steps.\n\nBest regards,\nRecruitment Team\n{{CompanyName}}"
        );
        Add(
            "APPLICATION_RECEIVED",
            "Recruitment",
            "Application received · candidate",
            "Application received",
            "Thank you. Your application has been received. The recruitment team will contact you about the next steps."
        );
        Add(
            "APPLICATION_REJECTED",
            "Recruitment",
            "Screening rejection",
            "Update on your job application",
            "Thank you for your interest and the time you invested in your application. After careful consideration, we will not be progressing your application for this role. We wish you every success in your job search."
        );
        Add(
            "REJECTION",
            "Recruitment",
            "Interview rejection",
            "Your application update",
            "Thank you for your interest and time. We will not be progressing your application for this vacancy. Please contact the recruitment team if you have questions."
        );
        Add(
            "OFFER_APPROVAL_REQUIRED",
            "Recruitment",
            "Offer approval required",
            "Job Offer Approval Required · {{OfferNo}} ({{CandidateName}})",
            "Hello,\n\nJob offer {{OfferNo}} for {{CandidateName}} ({{PositionTitle}} at {{CompanyName}}) requires your approval at Step {{StepOrder}} ({{StepName}}).\n\nProposed Start Date: {{StartDate}}\nOffer Expiry Date: {{ExpiryDate}}\n\nPlease sign in to HRMS Recruitment Management (Job Offers) to review the full employment terms and record your decision.",
            "OfferNo",
            "StepOrder"
        );
        //LEAVE
        Add(
            "APPROVAL_REQUIRED",
            "Approvals",
            "Approval required",
            "Approval required · {{ProcessName}} · {{ApplicantName}}",
            "Hello,\n\n{{ApplicantName}} submitted a {{ProcessName}} request that needs your approval at level {{LevelOrder}} ({{LevelName}}).\n\n{{Summary}}\n\nReview and decide here:\n{{ActionLink}}",
            "ActionLink",
            "ApplicantName"
        );
        Add(
            "APPROVAL_DECIDED",
            "Approvals",
            "Approval outcome",
            "{{ProcessName}} request {{Decision}}",
            "Hello {{ApplicantName}},\n\nYour {{ProcessName}} request was {{Decision}}.\n\n{{Summary}}\n\nApprover comment: {{Comment}}\n\nYou can review it in HRMS:\n{{ActionLink}}",
            "Decision"
        );

        void Update(string code, string name, string body, params string[] required) =>
            Add(
                code,
                "Recruitment",
                name,
                "Recruitment update · {{ApplicationNo}}",
                body,
                required
            );
        Update(
            "APPLICATION_RECEIVED_HR",
            "Application received · recruiter",
            "A candidate has submitted application {{ApplicationNo}}. Review it in Recruitment Management.",
            "ApplicationNo"
        );
        Update(
            "FILLUP_SUBMITTED",
            "Questionnaire submitted · recruiter",
            "Employee fill-up form version {{SubmissionVersion}} was submitted for {{ApplicationNo}}. Review it in Recruitment Management.",
            "ApplicationNo",
            "SubmissionVersion"
        );
        Update(
            "PREHIRE_SUBMITTED",
            "Pre-employment details submitted",
            "Candidate {{CandidateName}} ({{ApplicationNo}}) has submitted their Pre-Employment Information Form.\n\n{{ReviewInstructions}}",
            "ApplicationNo",
            "ReviewInstructions"
        );
        Update(
            "OFFER_RESPONSE_RECEIVED",
            "Candidate offer response",
            "The candidate's offer response is {{Decision}}. Review the application in HRMS.",
            "Decision"
        );
        Update(
            "OFFER_APPROVED",
            "Offer approved",
            "Job offer {{OfferNo}} has completed all required approvals and is ready for HR to review and send.",
            "OfferNo"
        );
        Update(
            "OFFER_RETURNED",
            "Offer returned for revision",
            "Job offer {{OfferNo}} was returned for revision:\n{{DecisionReason}}",
            "OfferNo",
            "DecisionReason"
        );
        Update(
            "OFFER_APPROVAL_REJECTED",
            "Offer approval rejected",
            "Job offer {{OfferNo}} was rejected during approval:\n{{DecisionReason}}",
            "OfferNo",
            "DecisionReason"
        );
        Update(
            "INTERVIEW_EVALUATIONS_READY",
            "Interview evaluations ready",
            "All required interview evaluations are submitted and ready for hiring decision in HRMS."
        );
        Update(
            "DECISION_OVERDUE_REMINDER",
            "Hiring decision overdue",
            "A hiring decision for application {{ApplicationNo}}, interview round {{RoundNo}}, is overdue. Review feedback and record the next step in HRMS.",
            "ApplicationNo",
            "RoundNo"
        );

        foreach (var code in new[] { "REQUISITION_SUBMITTED", "REQUISITION_DECIDED" })
            Add(
                code,
                "Recruitment",
                code == "REQUISITION_SUBMITTED"
                    ? "Requisition submitted / approval required"
                    : "Requisition updated",
                "Requisition update · {{RequisitionNo}}",
                "Requisition {{RequisitionNo}} has an update ({{Stage}}). Sign in to HRMS to review the details.",
                "RequisitionNo",
                "Stage"
            );
        Add(
            "COMPANY_EMAIL_ISSUED",
            "Onboarding",
            "Company email issued",
            "Your New Company Email Account & Login Steps · {{CompanyName}}",
            "Dear {{CandidateName}},\n\nWelcome to {{CompanyName}}! HR has processed your pre-employment information and created your official company email account.\n\n**Your Company Email Account**\n{{LoginEmail}}\n\n**Steps to Log In**\n{{LoginInstructions}}\n\nOnce you have signed in to your company email, check your inbox for the HRMS password-setup email to activate your employee portal.\n\nBest regards,\nHR & IT Team\n{{CompanyName}}",
            "LoginEmail"
        );
        Add(
            "WELCOME",
            "Onboarding",
            "Welcome / HRMS login setup",
            "Welcome to {{CompanyName}} — Set Up Your HRMS Account",
            "Dear {{CandidateName}},\n\nWelcome to {{CompanyName}}! Your employee profile and HRMS login account have been created.\n\n**Your HRMS Login Email**\n{{LoginEmail}}\n\n**Activate Your HRMS Account**\nPlease use the secure link below to set your password and sign in to the HRMS portal:\n{{ActionLink}}\n\nIf the setup link has expired, you can request a new one anytime using **Forgot password** on the sign-in page, or contact HR & IT Support for assistance.\n\nBest regards,\nHR & IT Team\n{{CompanyName}}",
            "ActionLink",
            "LoginEmail"
        );
        Add(
            "INTERVIEW_INVITATION",
            "Recruitment",
            "Choose interview slot",
            "Invitation to select your interview slot · {{VacancyTitle}} (Round {{RoundNo}})",
            "Dear {{CandidateName}},\n\nYou have been invited to schedule an interview for {{VacancyTitle}} (Round {{RoundNo}}) with {{InterviewerName}}.\n\nPlease choose your preferred 30-minute interview slot using this secure link:\n{{ActionLink}}\n\nThis link will expire according to recruitment policy. Once selected, your interview slot will be locked automatically.\n\nBest regards,\nRecruitment Team",
            "ActionLink",
            "RoundNo"
        );
        foreach (var cancelled in new[] { false, true })
            Add(
                cancelled ? "INTERVIEW_CANCELLED" : "INTERVIEW_APPOINTMENT",
                "Recruitment",
                cancelled ? "Interview cancellation" : "Interview appointment",
                cancelled ? "Interview cancelled" : "Interview appointment",
                "Interview round {{RoundNo}}.\nCompany timezone: {{TimeZone}}\nStart: {{StartTime}}\nEnd: {{EndTime}}\nLocation: {{Location}}\nMeeting: {{MeetingLink}}\n\nThe attached calendar (.ics) displays the time in your local timezone.",
                "RoundNo",
                "TimeZone",
                "StartTime",
                "EndTime",
                "Location",
                "MeetingLink"
            );
        Add(
            "WELCOME_ABOARD",
            "Onboarding",
            "Welcome aboard / first day",
            "Welcome Aboard to {{CompanyName}}, {{EmployeeName}}! 🎉",
            "**Welcome to the Team!**\nHi {{EmployeeName}},\n\nWe are thrilled to welcome you to {{CompanyName}}!\n\n**Employment & Reporting Details**\n- Position: {{PositionTitle}}\n- Department: {{DepartmentName}}\n- Start Date: {{StartDate}}\n- Reporting Location: {{BranchName}} {{BranchAddress}}\n- Reporting Manager: {{ManagerName}}\n- Arrival Time: 9:00 AM\n\n**Day 1 Checklist — What to Bring**\n- Original NRIC / Passport for identity verification\n- Original or certified copy of educational qualifications\n- Copy of bank statement header (matching submitted bank account)\n- Smart casual business attire\n\nOur IT and HR teams are preparing your workstation, credentials and welcome pack. Please contact HR with any questions.\n\nWarm regards,\nThe {{CompanyName}} People Team",
            "StartDate",
            "BranchName"
        );

        foreach (var (stage, subject, message) in AppraisalEmail.Templates)
            Add(AppraisalEmail.Prefix + stage, "KPI & Appraisal", subject, subject,
                message + "\n{{Deadline}}\nOpen HRMS\n{{ActionLink}}", "ActionLink");

        foreach (var category in new[] { "recruitment", "leave", "payroll", "assets", "appraisal", "general" })
        foreach (var reminder in new[] { false, true })
            Add(
                NotificationKey(category, reminder),
                "Notifications",
                category + (reminder ? " · reminder" : " · update"),
                "HRMS notification",
                "You have an HRMS update"
                    + (reminder ? " requiring attention" : "")
                    + ". Sign in to review your notifications:\n{{ActionLink}}",
                "ActionLink"
            );
        Add(
            "TRAINING_REMINDER",
            "Learning",
            "Training course reminder",
            "Training Reminder · {{CourseTitle}}",
            "Dear {{EmployeeName}},\n\nThis is a reminder from {{SupervisorName}} regarding your assigned training course on the HRMS Learning Portal:\n\n**Course Details**\n- Title: {{CourseTitle}}\n- Category: {{Category}}\n- Progress: {{Progress}}%\n- Due Date: {{DueDate}}\n\nPlease sign in to the learning portal to complete your training:\n{{ActionLink}}\n\nBest regards,\n{{SupervisorName}}\nHRMS Learning & Development",
            "ActionLink",
            "CourseTitle"
        );
        Add(
            "TRAINING_RECERTIFICATION_REMINDER",
            "Learning",
            "Training recertification reminder",
            "Certificate Renewal Reminder · {{CourseTitle}}",
            "Dear {{EmployeeName}},\n\nThis is a reminder from {{SupervisorName}} that your training certificate for the following course has expired and requires recertification on the HRMS Learning Portal:\n\n**Course Details**\n- Title: {{CourseTitle}}\n- Category: {{Category}}\n- Certificate Expired: {{ExpiredDate}}\n\nPlease sign in to the learning portal and select Recertify Now to renew your certification:\n{{ActionLink}}\n\nBest regards,\n{{SupervisorName}}\nHRMS Learning & Development",
            "ActionLink",
            "CourseTitle"
        );
        return list;
    }

    public static Dictionary<string, string> Sample(
        EmailTemplateDefinition definition,
        string? companyName = null
    ) =>
        definition.Variables.ToDictionary(
            x => x,
            x =>
                x switch
                {
                    "ActionLink" or "MeetingLink" =>
                        "https://example.invalid/hrms/preview-not-a-real-link",
                    "CandidateName" or "EmployeeName" or "ApplicantName" => "Alex Morgan (sample)",
                    "CompanyName" => companyName ?? "Example Company (fictional)",
                    "LoginEmail" or "RecipientEmail" => "alex@example.invalid",
                    "ExpiryDays" => "7",
                    "RoundNo" or "StepOrder" => "1",
                    "Salary" => "RM 4,500.00 (sample)",
                    "OfferNo" => "OFF-2026-001 (sample)",
                    "PositionTitle" => "Software Engineer (sample)",
                    "StartDate" or "ExpiryDate" or "LinkExpiryDate" or "DueDate" or "ExpiredDate" =>
                        "01 Jan 2030 (sample)",
                    "SupervisorName" => "Jane Doe (sample)",
                    "CourseTitle" => "Cybersecurity & PDPA Compliance (sample)",
                    "Category" => "Compliance (sample)",
                    "Progress" => "65",
                    "UpdateDetails" =>
                        "A fictional workflow update is ready for review. No real employee or candidate information is used.",
                    "TimeZone" => "Asia/Kuala_Lumpur (UTC+08:00)",
                    "StartTime" => "01 Jan 2030 09:00 (sample)",
                    "EndTime" => "01 Jan 2030 09:30 (sample)",
                    "ProcessName" => "Leave",
                    "Decision" => "approved",
                    "Comment" => "Approved. Enjoy your time off. (sample)",
                    "LevelName" => "Supervisor",
                    "Summary" => "Annual Leave · 02 Jan 2030 to 03 Jan 2030 (sample)",
                    "Deadline" => "Due 02 Jan 2030",
                    "HrNote" => "Please re-upload the signed offer letter PDF with all pages and signature visible.",
                    _ => "Sample " + Regex.Replace(x, "([a-z])([A-Z])", "$1 $2"),
                }
        );
}
