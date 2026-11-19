using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class OfferLetterTemplatesModel(
    HrmsDbContext db,
    RecruitmentSecurity security,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess? Access { get; private set; }
    public string CompanyName { get; private set; } = "Company";
    public bool CanOpenEmailTemplates { get; private set; }

    [BindProperty(SupportsGet = true)]
    public string? Template { get; set; }

    public string ActiveTemplateCode { get; private set; } = "STANDARD_PERMANENT";

    public sealed record TemplatePreviewItem(
        string Code,
        string Title,
        string Summary,
        string EmploymentTypeLabel,
        string PreviewHtml);

    public List<TemplatePreviewItem> Templates { get; private set; } = [];

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = await navigation.GetRecruitmentAccessAsync(User, RecruitmentModuleSlugs.OfferLetterTemplates, ct);
        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, Template });
        }

        var companyId = security.Company;
        var companyInfo = await db.Companies.AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new { c.CompanyName })
            .FirstOrDefaultAsync(ct);

        CompanyName = !string.IsNullOrWhiteSpace(companyInfo?.CompanyName) ? companyInfo.CompanyName : "Sample Company Sdn Bhd";
        var branchName = await db.BranchSites.AsNoTracking()
            .Where(b => b.CompanyId == companyId && b.DeletedAt == null && b.IsActive)
            .OrderByDescending(b => b.IsHeadOffice)
            .ThenBy(b => b.Id)
            .Select(b => b.SiteName)
            .FirstOrDefaultAsync(ct) ?? "Head Office";

        var emailAccess = await navigation.GetModuleAccessAsync(User, EmailTemplateAdminService.CompanySlug, ct);
        CanOpenEmailTemplates = emailAccess != null;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var startDate = today.AddDays(30);
        var expiryDate = today.AddDays(7);

        Templates =
        [
            new TemplatePreviewItem(
                "STANDARD_PERMANENT",
                Loc.T(RecruitmentRules.OfferTemplateTitle("STANDARD_PERMANENT")),
                Loc.T("Standard offer layout for permanent full-time positions with standard probation and benefits."),
                Loc.T("Permanent"),
                RecruitmentService.BuildOfferLetterHtml(
                    candidateName: "Aisyah Rahman",
                    positionTitle: "Senior Software Engineer",
                    companyName: CompanyName,
                    departmentName: "Engineering",
                    branchName: branchName,
                    managerName: "Daniel Lim",
                    employmentTypeName: "Permanent",
                    offerNo: "OFF-2026-SAMPLE",
                    offerDate: today,
                    basicSalary: 7500m,
                    salaryFrequency: "Monthly",
                    proposedStartDate: startDate,
                    probationMonths: 3,
                    contractEndDate: null,
                    expiryDate: expiryDate,
                    templateCode: "STANDARD_PERMANENT",
                    specialTerms: "Eligible for annual performance bonus, medical insurance coverage, and hybrid work arrangement upon confirmation.")),
            new TemplatePreviewItem(
                "FIXED_TERM_CONTRACT",
                Loc.T(RecruitmentRules.OfferTemplateTitle("FIXED_TERM_CONTRACT")),
                Loc.T("Contract offer layout including an explicit Contract End Date row alongside salary and probation details."),
                Loc.T("Fixed-Term Contract"),
                RecruitmentService.BuildOfferLetterHtml(
                    candidateName: "Jason Tan",
                    positionTitle: "Project Coordinator",
                    companyName: CompanyName,
                    departmentName: "Operations",
                    branchName: branchName,
                    managerName: "Nurul Huda",
                    employmentTypeName: "Contract / Fixed-Term",
                    offerNo: "OFF-2026-SAMPLE",
                    offerDate: today,
                    basicSalary: 5200m,
                    salaryFrequency: "Monthly",
                    proposedStartDate: startDate,
                    probationMonths: 1,
                    contractEndDate: startDate.AddYears(1).AddDays(-1),
                    expiryDate: expiryDate,
                    templateCode: "FIXED_TERM_CONTRACT",
                    specialTerms: "This is a 12-month fixed-term contract assignment. Renewal is subject to project requirements and mutual written agreement.")),
            new TemplatePreviewItem(
                "EXECUTIVE_OFFER",
                Loc.T(RecruitmentRules.OfferTemplateTitle("EXECUTIVE_OFFER")),
                Loc.T("Senior leadership and C-suite offer layout highlighting executive compensation and special terms."),
                Loc.T("Permanent (Executive)"),
                RecruitmentService.BuildOfferLetterHtml(
                    candidateName: "Dr. Kavitha Nair",
                    positionTitle: "Chief Executive Officer",
                    companyName: CompanyName,
                    departmentName: "Executive Management",
                    branchName: branchName,
                    managerName: "Board of Directors",
                    employmentTypeName: "Permanent",
                    offerNo: "OFF-2026-SAMPLE",
                    offerDate: today,
                    basicSalary: 25000m,
                    salaryFrequency: "Monthly",
                    proposedStartDate: startDate,
                    probationMonths: 6,
                    contractEndDate: null,
                    expiryDate: expiryDate,
                    templateCode: "EXECUTIVE_OFFER",
                    specialTerms: "Includes executive car allowance, annual leadership incentive plan subject to KPI targets, and 3 months' mutual notice period post-confirmation."))
        ];

        var requested = (Template ?? "").Trim().ToUpperInvariant();
        if (Templates.Any(t => t.Code == requested))
        {
            ActiveTemplateCode = requested;
        }

        return Page();
    }
}
