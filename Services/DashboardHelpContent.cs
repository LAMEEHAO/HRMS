using System.Net.Mail;
using System.Text.RegularExpressions;

namespace HrmsLogin.Services;

public sealed record DashboardHelpGuide(string Title, string Description, string Url);
public sealed record DashboardSupportContact(string Label, string Email);
public sealed record DashboardHelpView(string PageTitle, string Introduction, IReadOnlyList<string> Steps,
    IReadOnlyList<DashboardHelpGuide> Guides, IReadOnlyList<DashboardSupportContact> Contacts);

/// <summary>Static product guidance, not record data. Links come only from this user's resolved menu.</summary>
public static class DashboardHelpContent
{
    public static DashboardHelpView Build(RoleDashboardDefinition? menu, string? module, string? title, IConfiguration config)
    {
        var items = (menu?.Groups.SelectMany(x => x.Items) ?? []).Concat(menu?.TopLevelItems ?? [])
            .Where(x => !x.IsSection && Regex.IsMatch(x.Slug, "^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant))
            .DistinctBy(x => x.Slug).ToDictionary(x => x.Slug, StringComparer.OrdinalIgnoreCase);
        var steps = Translate(Steps(module ?? ""));
        var guides = new List<DashboardHelpGuide>();
        foreach (var slug in new[] { module, "course-catalogue", "my-training", "team-training", "courses-training", "learning-assign-users", "training-records", "learning-audit-trail", "shared-course-library", "my-leave", "my-payslip", "employee-list", RecruitmentModuleSlugs.Requisitions, "interview-schedules", RecruitmentModuleSlugs.Interviews, "email-templates", "asset-exit-clearance" }.Where(x => x != null).Distinct())
        {
            if (!items.TryGetValue(slug!, out var item) || menu == null) continue;
            guides.Add(new(HrmsLogin.Services.Localization.Loc.T(item.Title), Translate(Steps(item.Slug))[0].Replace("\n", " "), $"/Dashboard/{Uri.EscapeDataString(menu.Slug)}/module/{Uri.EscapeDataString(item.Slug)}"));
            if (guides.Count == 4) break;
        }
        var contacts = new List<DashboardSupportContact>();
        foreach (var (key, label) in new[] { ("HrEmail", "HR support"), ("ItEmail", "IT support") })
        {
            // Explicit public support configuration only; never infer from SMTP, account or employee data.
            var value = config["Help:" + key]?.Trim();
            if (value is { Length: > 0 and <= 254 } && !value.Any(char.IsControl) && value.IndexOfAny(['?', '#', '%', '&', '/', '\\', ':']) < 0
                && MailAddress.TryCreate(value, out var address) && address.DisplayName.Length == 0
                && string.Equals(value, address.Address, StringComparison.OrdinalIgnoreCase)) contacts.Add(new(HrmsLogin.Services.Localization.Loc.T(label), address.Address));
        }
        return new(string.IsNullOrWhiteSpace(title) ? HrmsLogin.Services.Localization.Loc.T("Your workspace") : HrmsLogin.Services.Localization.Loc.T(title), HrmsLogin.Services.Localization.Loc.T("A quick guide to the page you are viewing."), steps, guides, contacts);
    }

    // Each line of a step (heading and instructions) is translated on its own; the keys are the English lines below.
    private static string[] Translate(string[] steps) =>
        steps.Select(step => string.Join('\n', step.Split('\n').Select(HrmsLogin.Services.Localization.Loc.T))).ToArray();

    private static string[] Steps(string slug) => (slug switch
    {
        RecruitmentModuleSlugs.Requisitions => "requisitions",
        RecruitmentModuleSlugs.Interviews => "interviews",
        RecruitmentModuleSlugs.Offers => "job-offers",
        _ => slug
    }) switch
    {
        "my-leave" => ["Check your leave balance and dates before applying.", "Choose the leave type, complete the required details and submit for approval.", "Track the decision in My Leave. Marking a notification read does not approve leave."],
        "my-payslip" => ["Choose the available payroll period to view your published payslip.", "Open or download only your own payslip. Contact HR about missing periods or discrepancies."],
        "appraisal-360" => ["Create a round. Add questions and choose who reviews whom.", "Open the round. Reviewers rate and submit in Assigned to Me under 360° Feedback.", "Once all assigned reviews are in, independent HR can release a summary. At least one reviewer group needs 3 responses.", "Employees see their summary in My Appraisal. Ratings appear only for groups with 3 or more responses."],
        "assigned-peer-reviews" or "assigned-360-reviews" => ["Open a task from To complete. Use the type filter to find Peer or 360° feedback.", "Rate each question and add optional comments. Save draft to return later.", "Submit when finished. Your response locks; only authorized HR sees the individual answers."],
        "employee-list" => ["Search or filter employees before opening a profile.", "Use the row actions to view details or make permitted changes.", "A missing login account does not mean the employee record is unused. Preserve employment and payroll history."],
        "requisitions" or "hiring-requests" => ["Review existing requisitions before adding a new request.", "Save a draft while preparing the request; submit when all required details are ready.", "Follow the approval checkpoints. HR enters salary details during HR review."],
        "interview-schedules" or "interviews" or "my-interviews" => ["Filter the schedule and open an interview to see its details.", "Check the displayed timezone, interviewer and meeting format.", "Use the available scorecard or scheduling actions only within your assigned permissions."],
        "job-offers" => ["Open the candidate's offer to review its current stage and terms.", "Complete the required approvals before sending an offer.", "Sending, returning and rejecting are separate actions; check the selected action and reason before confirming."],
        "offer-letter-templates" => ["Switch between the Standard Permanent, Fixed-Term Contract and Executive Offer tabs to preview each layout.", "Review the sample placeholders and clauses that will be populated from the candidate's job offer.", "Select the matching template code in Section C when preparing a candidate's offer."],
        "recruitment-user-groups-setup" => ["Checked groups in Assignable User Groups appear when assigning employee user groups in this company.", "Uncheck any administrative or restricted group you want to exclude.", "Newly created user groups in User Group Setup automatically start checked."],
        "recruitment-email-delivery" => ["Monitor outgoing system, onboarding, and recruitment emails queued in the email outbox.", "Filter or review status and attempts to diagnose delivery errors.", "Use Retry on queued or failed items once SMTP settings are resolved."],
        "email-templates" => ["Open a message type and keep its required placeholders.", "Preview with fictional data, then save a draft. Saving does not change live wording.", "Publishing requires permission and a reason. A queued test email is not confirmation of delivery."],
        "asset-exit-clearance" => ["Open an employee exit and review the assigned assets and clearance items.", "Record returns or exceptions using the available actions and evidence.", "Only finalize clearance when the required items and approvals are complete."],
        "appraisal-cycles" =>
        [
            "Find a cycle\nSearch by name or code, or filter by stage.\nSelect a cycle to see its deadlines, progress and actions.",
            "Create and publish a template\nAdd KPI or rating sections, then save the draft.\nMake the section weights total 100%. Within each rating section, make the criterion weights total 100%.\nPublish the template so you can use it in a cycle.",
            "Manage template versions\nUse Templates to find drafts and earlier versions.\nCreate a new version to revise a published template.\nRetire a version to remove it from new cycle selection.",
            "Set or change dates\nUse Add cycle to pick a published template and set deadlines.\nUse See details to edit dates, or Shift schedule to preview moving them together.\nSave to apply changes. Give a reason if the cycle is open.",
            "Assign and track employees\nUse Assign employee to select one or more eligible employees.\nChoose an independent reviewer and, optionally, an independent HR finalizer.\nUse Participant progress to check stages, update assignments or cancel a review.",
            "Open, close or reopen a cycle\nAssign employees before opening the cycle.\nFinish or cancel incomplete reviews before closing.\nGive a reason for each stage change. Historical cycles are read-only."
        ],
        "my-scorecard" => ["Propose measurable goals and submit the goal set for your reviewer's agreement.", "Complete your self-assessment after agreement. Save a draft or submit when ready; submitted inputs are locked.", "Manager results appear after HR finalization. Acknowledgement means you have read the result, not that you agree."],
        "my-appraisal" or "self-assessment" => ["Track your review\nUse My reviews for progress and released results.\nUse Self assessment to complete ratings and supporting comments; save a draft or submit when ready.", "Follow the next step\nAgree goals before assessment. Submitted inputs lock until returned.\nRead and acknowledge results after HR releases them.", "Your available tabs and actions follow your saved company permissions."],
        "team-scorecards" => ["Open a review explicitly assigned to you in the active company.", "Agree or return the employee's goals, then complete an independent manager assessment after self-submission.", "Submit your review to independent HR. Self-ratings and manager ratings are kept separate."],
        "team-appraisals" or "review-subordinates" => ["Manage assigned reviews\nUse All appraisals to track progress.\nOpen a review to see the employee's goals and available actions.", "Review and submit\nAgree or return goals, then complete your assessment after the employee submits.\nSubmit to independent HR for finalization.", "Only explicitly assigned reviews and permitted actions appear."],
        "staff-scorecard" => ["Review only records allowed by your company's sensitive-content permissions.", "Return incomplete reviews or independently finalize the manager's submitted assessment with a reason.", "Private HR notes need a separate permission and are excluded from employee results and notifications."],
        "corporate-kpi" =>
        [
            "Track company performance\nCompare company targets with actual results.\nUse Map to see linked sites, or Table for a compact list.",
            "Find a KPI\nChoose a cycle, active or archived records, and search by title or owner.\nFilters update automatically. Use status chips to narrow results. The info icon explains each status.",
            "Create and publish\nUse Add KPI to set its owner, target, unit, deadline and score weight.\nSave a draft, then publish when ready. Editing a published KPI creates a new draft version.",
            "Choose how results are calculated\nManual entry — enter the actual yourself.\nSum — add site results, such as 90 + 40 = 130 jobs.\nRate — combine site counts, such as 130 completed / 150 total = 86.67%. Use % as the unit.",
            "Review progress and linked sites\nClick a KPI to open its details and reading history. Update progress for manual KPIs.\nExpand the linked-site chip to compare sites; use the arrow to open a site KPI. Automatic results need compatible, complete site readings.",
            "Check the company score\nSelect a cycle to see its weighted score, weight distribution and Needs attention.\nSet the scoring weights to total 100%. Required KPIs need an actual result for a complete score.",
            "Manage records\nArchive a KPI with a reason to remove it from active scoring while keeping its history.\nAvailable changes depend on your permissions and the cycle stage. Linking a KPI does not automatically assign employee goals."
        ],
        "site-operational-kpi" =>
        [
            "What this page does\nTrack each site's targets, actual results and progress.",
            "Find an objective\nChoose a cycle, search, or select a status chip. Results update automatically.\nClick a site to focus its objectives; click again to show all. Switch Cards or Table for another view.",
            "Create and publish\nAdd objective → set site, owner, target and due date → save draft → publish.\nEditing a published objective creates a new draft version.",
            "Record progress\nOpen an objective to update its actual result and view reading history.\nUpdates need a published definition, an open cycle and permission.",
            "Understand the summary\nSite performance averages recorded, published results on this page. Missing results are excluded.\nContributes to opens the linked Corporate KPI. Only configured site rollups affect its actual result.",
            "Keep assignments separate\nPublishing does not assign employee goals. Assign them explicitly.\nSite archiving is not available yet."
        ],
        "notifications" => ["Use filters to find unread updates or tasks that need action.", "Open a notification to view the record, subject to your current permissions.", "Mark read only changes your inbox. It does not approve, reject or complete the task."],
        "course-catalogue" or "courses-catalogue" or "catalogue" => ["Browse available courses or use the search box and category pills to find training.", "Open a course card to review its syllabus, estimated duration and completion requirements.", "Click Enroll to begin elective courses, or launch Required courses directly to fulfill compliance."],
        "my-training" or "my-training-progress" or "my-training-history" or "my-learning" => ["Track your required compliance courses, in-progress modules and completion deadlines.", "Click Continue Learning to resume your latest lesson or start an assigned training course.", "Complete all syllabus modules and pass the final quiz to earn verifiable certificates."],
        "course-player" or "learning-player" => ["Watch video lessons or review training materials in the main player view.", "Use the syllabus sidebar to navigate through lessons and track module completion.", "Complete all lessons sequentially to unlock the end-of-course assessment."],
        "course-quiz" or "learning-quiz" => ["Review the passing score requirement, question count and time limit before starting.", "Select your answers for each question and review your selections before final submission.", "Passing immediately generates a verifiable certificate; failed attempts record your score."],
        "course-certificate" or "learning-certificate" => ["Verify the recipient name, course title, completion date and unique certificate code.", "Use the Print Certificate button to download or print a formal certificate copy.", "Certificates remain permanently recorded in your training history and company records."],
        "team-training" or "team-training-progress" or "team-learning" => ["Review compliance rates and course progress across your direct reports and department members.", "Expand any employee row to inspect module completion, quiz attempts and due dates.", "Use Send Reminder to notify learners of pending or overdue courses, or export team summaries."],
        "courses-training" or "course-index" or "course-management" => ["Create and manage company courses, structure syllabus modules and configure quiz requirements.", "Publish courses to make them available in the catalogue, or save drafts while designing content.", "Set auto-enrollment rules by department or role to automate mandatory onboarding and compliance."],
        "learning-assign-users" or "assign-users" => ["Select a published course, filter employees by department or keyword, and assign learners to the latest course version.", "Configure whether the course stays Assigned Only or appears in the Open Catalogue with optional auto-enrolment rules.", "Monitor the course roster below to unassign incomplete enrollments or move in-progress learners to newer versions."],
        "course-editor" => ["Enter the course title, category, description and estimated duration.", "Add syllabus modules and attach video links, reading documents or downloadable materials.", "Configure quiz questions, answer options and the minimum passing percentage before publishing."],
        "training-records" or "training-progress" or "learning-records" => ["Search and filter employee training completions across courses, departments and dates.", "Inspect certificate details and completion records to verify statutory and company compliance.", "Export the training register to CSV for external regulatory audits and compliance reporting."],
        "learning-audit-trail" => ["Filter learning events by date, action type, actor or course to inspect learning activity.", "Review changes to course configurations, quiz submissions, certificate issuances and enrollment updates.", "Learning audit trail records are immutable and read-only for compliance verification."],
        "shared-course-library" or "shared-courses" => ["Explore standardized group-wide courses available across all operating companies.", "Review shared course versions, draft revisions and curriculum before publishing to subsidiaries.", "Track cross-company learner progress analytics while preserving multi-entity data privacy."],
        "shared-course-editor" => ["Configure course details, category and multi-company distribution permissions.", "Structure shared syllabus modules and standardized assessment questions.", "Publish group courses to synchronize standardized learning materials across subsidiaries."],
        _ when slug.Contains("audit", StringComparison.OrdinalIgnoreCase) => ["Filter by the available dates, actions and records to find an event.", "Open event details to review the recorded actor and changes. Audit history is read-only."],
        "" => ["Use the sidebar or search to open a page available to your user group.", "The bell shows updates for your current company. Open a record to act on it.", "Switch company deliberately before working with another company's records."],
        _ => ["Use the page filters to find the record you need, then open its details.", "Available actions depend on your user group, company and the record's current state.", "Review required fields and confirmation messages before saving. Contact HR or IT if you need help."]
    };
}
