using HrmsLogin.Services.Localization;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentSetupModel(
    INavigationPermissionService navigation,
    RecruitmentSecurity security) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;

    public sealed record SetupCard(
        string Code,
        string Title,
        string Description,
        string Slug,
        string Url,
        bool IsAllowed,
        string? Icon = null,
        string ButtonLabel = "Configure");

    public List<SetupCard> Cards { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Setup, ct))!;
        if (Access == null) return Forbid();

        var formFields = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.FormFields, ct);
        var reqApproval = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RequisitionApprovalSetup, ct);
        var offApproval = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.OfferApprovalSetup, ct);
        var offerTemplates = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.OfferLetterTemplates, ct);
        var userGroupsSetup = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RecruitmentUserGroupsSetup, ct);
        var intApproval = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.InterviewApprovalSetup, ct);
        var intTemplates = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.InterviewTemplatesSetup, ct);
        var refLists = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RecruitmentReferenceLists, ct);
        var emailDelivery = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RecruitmentEmailDelivery, ct);
        var careerPage = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.CareerPageSetup, ct);

        Cards =
        [
            new SetupCard(
                "FORM_FIELDS",
                Loc.T("Form fields setup"),
                Loc.T("Configure field display labels, visibility and mandatory requirements for recruitment forms."),
                RecruitmentModuleSlugs.FormFields,
                Url.Page("/Dashboard/FormFieldsSetup", new { roleDashboard = Definition.Slug })!,
                formFields != null),
            new SetupCard(
                "REQ_APPROVAL",
                Loc.T("Requisition approval flow"),
                Loc.T("Configure departmental HR review rules, designated reviewers, and automatic routing rules."),
                RecruitmentModuleSlugs.RequisitionApprovalSetup,
                Url.Page("/Dashboard/RequisitionApprovalSetup", new { roleDashboard = Definition.Slug })!,
                reqApproval != null),
            new SetupCard(
                "OFFER_APPROVAL",
                Loc.T("Offer approval flow"),
                Loc.T("Manage multi-step job offer approval chains, reviewer limits, and thresholds."),
                RecruitmentModuleSlugs.OfferApprovalSetup,
                Url.Page("/Dashboard/OfferApprovalSetup", new { roleDashboard = Definition.Slug })!,
                offApproval != null),
            new SetupCard(
                "OFFER_TEMPLATES",
                Loc.T("Offer letter templates"),
                Loc.T("Preview all 3 built-in employment offer letter templates (Standard, Fixed-Term Contract, Executive)."),
                RecruitmentModuleSlugs.OfferLetterTemplates,
                Url.Page("/Dashboard/OfferLetterTemplates", new { roleDashboard = Definition.Slug })!,
                offerTemplates != null,
                ButtonLabel: Loc.T("Preview templates")),
            new SetupCard(
                "ONBOARDING_USER_GROUPS",
                Loc.T("Onboarding user groups setup"),
                Loc.T("Configure which HRMS user groups are assignable or restricted when converting a candidate to an employee."),
                RecruitmentModuleSlugs.RecruitmentUserGroupsSetup,
                Url.Page("/Dashboard/RecruitmentUserGroupsSetup", new { roleDashboard = Definition.Slug })!,
                userGroupsSetup != null),
            new SetupCard(
                "INTERVIEW_APPROVAL",
                Loc.T("Interview decision approval flow"),
                Loc.T("Configure 1-step user group approval for final interview evaluations and hiring decisions."),
                RecruitmentModuleSlugs.InterviewApprovalSetup,
                Url.Page("/Dashboard/InterviewApprovalSetup", new { roleDashboard = Definition.Slug })!,
                intApproval != null),
            new SetupCard(
                "INTERVIEW_TEMPLATES",
                Loc.T("Interview templates & scorecards"),
                Loc.T("Design standardized evaluation criteria, scoring rubrics, and scorecard templates per position."),
                RecruitmentModuleSlugs.InterviewTemplatesSetup,
                Url.Page("/Dashboard/InterviewTemplatesSetup", new { roleDashboard = Definition.Slug })!,
                intTemplates != null),
            new SetupCard(
                "REFERENCE_LISTS",
                Loc.T("Recruitment reference lists"),
                Loc.T("Manage recruitment candidate sources, vacancy statuses, and interview category reference data."),
                RecruitmentModuleSlugs.RecruitmentReferenceLists,
                Url.Page("/Dashboard/RecruitmentReferenceLists", new { roleDashboard = Definition.Slug })!,
                refLists != null),
            new SetupCard(
                "CAREER_PAGE_SETUP",
                Loc.T("Career page settings"),
                Loc.T("Configure public career portal URL slug, company headline, theme accent colour, and contact email."),
                RecruitmentModuleSlugs.CareerPageSetup,
                Url.Page("/Dashboard/CareerPageSetup", new { roleDashboard = Definition.Slug })!,
                careerPage != null)
        ];

        if (emailDelivery != null)
        {
            Cards.Add(new SetupCard(
                "EMAIL_DELIVERY",
                Loc.T("Email delivery status"),
                Loc.T("Monitor recruitment notifications, SMTP queue health, and delivery failure diagnostics."),
                RecruitmentModuleSlugs.RecruitmentEmailDelivery,
                Url.Page("/Dashboard/RecruitmentEmailDelivery", new { roleDashboard = Definition.Slug })!,
                true));
        }

        return Page();
    }
}
