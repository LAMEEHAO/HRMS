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
        var steps = Steps(module ?? "");
        var guides = new List<DashboardHelpGuide>();
        foreach (var slug in new[] { module, "my-leave", "my-payslip", "employee-list", RecruitmentModuleSlugs.Requisitions, "interview-schedules", RecruitmentModuleSlugs.Interviews, "email-templates", "asset-exit-clearance" }.Where(x => x != null).Distinct())
        {
            if (!items.TryGetValue(slug!, out var item) || menu == null) continue;
            guides.Add(new(item.Title, Steps(item.Slug)[0], $"/Dashboard/{Uri.EscapeDataString(menu.Slug)}/module/{Uri.EscapeDataString(item.Slug)}"));
            if (guides.Count == 4) break;
        }
        var contacts = new List<DashboardSupportContact>();
        foreach (var (key, label) in new[] { ("HrEmail", "HR support"), ("ItEmail", "IT support") })
        {
            // Explicit public support configuration only; never infer from SMTP, account or employee data.
            var value = config["Help:" + key]?.Trim();
            if (value is { Length: > 0 and <= 254 } && !value.Any(char.IsControl) && value.IndexOfAny(['?', '#', '%', '&', '/', '\\', ':']) < 0
                && MailAddress.TryCreate(value, out var address) && address.DisplayName.Length == 0
                && string.Equals(value, address.Address, StringComparison.OrdinalIgnoreCase)) contacts.Add(new(label, address.Address));
        }
        return new(string.IsNullOrWhiteSpace(title) ? "Your workspace" : title, "A quick guide to the page you are viewing.", steps, guides, contacts);
    }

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
        "employee-list" => ["Search or filter employees before opening a profile.", "Use the row actions to view details or make permitted changes.", "A missing login account does not mean the employee record is unused. Preserve employment and payroll history."],
        "requisitions" or "hiring-requests" => ["Review existing requisitions before adding a new request.", "Save a draft while preparing the request; submit when all required details are ready.", "Follow the approval checkpoints. HR enters salary details during HR review."],
        "interview-schedules" or "interviews" or "my-interviews" => ["Filter the schedule and open an interview to see its details.", "Check the displayed timezone, interviewer and meeting format.", "Use the available scorecard or scheduling actions only within your assigned permissions."],
        "job-offers" => ["Open the candidate's offer to review its current stage and terms.", "Complete the required approvals before sending an offer.", "Sending, returning and rejecting are separate actions; check the selected action and reason before confirming."],
        "email-templates" => ["Open a message type and keep its required placeholders.", "Preview with fictional data, then save a draft. Saving does not change live wording.", "Publishing requires permission and a reason. A queued test email is not confirmation of delivery."],
        "asset-exit-clearance" => ["Open an employee exit and review the assigned assets and clearance items.", "Record returns or exceptions using the available actions and evidence.", "Only finalize clearance when the required items and approvals are complete."],
        "appraisal-cycles" =>
        [
            "Use Cycle roadmap to search by name or code and filter by stage. The timeline shows deadlines and marks today when it falls in view. Select a cycle to see its dates, progress and available actions.",
            "Use Templates to find drafts, published versions and historical templates. Create template lets you add KPI or rating sections. Section weights must total 100%, and rating criteria must total 100% within their section.",
            "Save template to keep a draft, then publish it with a reason to use it in a cycle. Create a new version to revise published content. Retire a version to remove it from new cycle selection.",
            "Use Add cycle to select a published template and set the review period and deadlines. Open See details to review or edit a saved cycle. Shift schedule previews changes to all dates. Review and save them in the editor, and give a reason when changing an open cycle.",
            "Use Assign employee to assign one or several eligible employees to an independent reviewer and optionally select an independent HR finalizer. Check employee eligibility and use Participant progress to track assignments, change the reviewer or finalizer, or cancel a review when permitted.",
            "Open the cycle after assigning employees. Finish or cancel incomplete reviews before closing. Enter a reason when opening, closing or reopening. Historical cycles are read-only, and available controls depend on your permissions."
        ],
        "my-scorecard" or "my-appraisal" or "self-assessment" => ["Propose measurable goals and submit the goal set for your reviewer's agreement.", "Complete your self-assessment after agreement. Save a draft or submit when ready; submitted inputs are locked.", "Manager results appear after HR finalization. Acknowledgement means you have read the result, not that you agree."],
        "team-scorecards" or "team-appraisals" or "review-subordinates" => ["Open a review explicitly assigned to you in the active company.", "Agree or return the employee's goals, then complete an independent manager assessment after self-submission.", "Submit your review to independent HR. Self-ratings and manager ratings are kept separate."],
        "staff-scorecard" => ["Review only records allowed by your company's sensitive-content permissions.", "Return incomplete reviews or independently finalize the manager's submitted assessment with a reason.", "Private HR notes need a separate permission and are excluded from employee results and notifications."],
        "corporate-kpi" or "site-operational-kpi" => ["Create a measurable company or site objective with an owner, target and due date.", "Publish its definition, then update actual progress. Changing published wording creates a new draft version.", "Employee goals reference objectives through explicit assignment; parent changes do not rewrite agreed employee goals."],
        "notifications" => ["Use filters to find unread updates or tasks that need action.", "Open a notification to view the record, subject to your current permissions.", "Mark read only changes your inbox. It does not approve, reject or complete the task."],
        _ when slug.Contains("audit", StringComparison.OrdinalIgnoreCase) => ["Filter by the available dates, actions and records to find an event.", "Open event details to review the recorded actor and changes. Audit history is read-only."],
        "" => ["Use the sidebar or search to open a page available to your user group.", "The bell shows updates for your current company. Open a record to act on it.", "Switch company deliberately before working with another company's records."],
        _ => ["Use the page filters to find the record you need, then open its details.", "Available actions depend on your user group, company and the record's current state.", "Review required fields and confirmation messages before saving. Contact HR or IT if you need help."]
    };
}
