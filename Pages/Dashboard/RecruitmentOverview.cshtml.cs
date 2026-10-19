using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentOverviewModel(
    INavigationPermissionService navigation,
    RecruitmentSecurity security,
    RecruitmentPipelineService pipeline) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess? Access { get; private set; }
    public List<PipelineStageItem> PipelineStages { get; private set; } = [];
    public List<NeedsActionItem> NeedsActionItems { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        Access = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Overview, ct);
        if (Access == null)
        {
            // Fallback: If user has no overview access, redirect to first permitted stage
            foreach (var slug in new[]
            {
                RecruitmentModuleSlugs.Requisitions,
                RecruitmentModuleSlugs.Vacancies,
                RecruitmentModuleSlugs.Candidates,
                RecruitmentModuleSlugs.Interviews,
                RecruitmentModuleSlugs.Offers,
                RecruitmentModuleSlugs.Onboarding
            })
            {
                if (await navigation.GetModuleAccessAsync(User, slug, ct) != null)
                {
                    if (RecruitmentModuleSlugs.TryResolveRedirect(slug, null, out var target, out _))
                        return RedirectToPage(target, new { roleDashboard = Definition.Slug });
                }
            }

            return Forbid();
        }

        if (!RecruitmentStageAccess.HasCompanyScope(Access)) return Forbid();
        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "overview", ct);
        NeedsActionItems = await pipeline.GetNeedsActionItemsAsync(User, companyId, Definition.Slug, ct);

        return Page();
    }
}
