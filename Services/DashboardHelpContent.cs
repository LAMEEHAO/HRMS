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
        RecruitmentModuleSlugs.Onboarding => "onboarding",
        _ => slug
    }) switch
    {
        "my-leave" => ["Check your leave balance and dates before applying.", "Choose the leave type, complete the required details and submit for approval.", "Track the decision in My Leave. Marking a notification read does not approve leave."],
        "my-payslip" => ["Choose the available payroll period to view your published payslip.", "Open or download only your own payslip. Contact HR about missing periods or discrepancies."],
        "employee-list" => ["Search or filter employees before opening a profile.", "Use the row actions to view details or make permitted changes.", "A missing login account does not mean the employee record is unused. Preserve employment and payroll history."],
        "requisitions" or "hiring-requests" => ["Review existing requisitions before adding a new request.", "Save a draft while preparing the request; submit when all required details are ready.", "Follow the approval checkpoints. HR enters salary details during HR review."],
        "interview-schedules" or "interviews" or "my-interviews" => ["Filter the schedule and open an interview to see its details.", "Check the displayed timezone, interviewer and meeting format.", "Use the available scorecard or scheduling actions only within your assigned permissions."],
        "job-offers" => ["Open the candidate's offer to review its current stage and terms.", "Complete the required approvals before sending an offer.", "Sending, returning and rejecting are separate actions; check the selected action and reason before confirming."],
        "onboarding" => ["Open the new hire's onboarding record and review the checklist.", "Complete your assigned tasks and check required documents before progressing."],
        "email-templates" => ["Open a message type and keep its required placeholders.", "Preview with fictional data, then save a draft. Saving does not change live wording.", "Publishing requires permission and a reason. A queued test email is not confirmation of delivery."],
        "asset-exit-clearance" => ["Open an employee exit and review the assigned assets and clearance items.", "Record returns or exceptions using the available actions and evidence.", "Only finalize clearance when the required items and approvals are complete."],
        "notifications" => ["Use filters to find unread updates or tasks that need action.", "Open a notification to view the record, subject to your current permissions.", "Mark read only changes your inbox. It does not approve, reject or complete the task."],
        _ when slug.Contains("audit", StringComparison.OrdinalIgnoreCase) => ["Filter by the available dates, actions and records to find an event.", "Open event details to review the recorded actor and changes. Audit history is read-only."],
        "" => ["Use the sidebar or search to open a page available to your user group.", "The bell shows updates for your current company. Open a record to act on it.", "Switch company deliberately before working with another company's records."],
        _ => ["Use the page filters to find the record you need, then open its details.", "Available actions depend on your user group, company and the record's current state.", "Review required fields and confirmation messages before saving. Contact HR or IT if you need help."]
    };
}
