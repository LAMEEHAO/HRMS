using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class OnboardingStagesSetupModel(
    HrmsDbContext db,
    RecruitmentSecurity security,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;

    public sealed record StageWithTasks(
        OnboardingStageDefinition Stage,
        List<OnboardingTaskTemplate> Tasks);

    public List<StageWithTasks> Stages { get; private set; } = [];

    [BindProperty] public long? StageId { get; set; }
    [BindProperty] public string StageCode { get; set; } = "";
    [BindProperty] public string StageName { get; set; } = "";
    [BindProperty] public string? StageDescription { get; set; }
    [BindProperty] public int StageSequence { get; set; } = 1;
    [BindProperty] public bool IsFinalStage { get; set; }
    [BindProperty] public bool IsActive { get; set; } = true;

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.OnboardingStagesSetup, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Onboarding, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return Access != null;
    }

    private async Task LoadDataAsync(CancellationToken ct)
    {
        var companyId = security.Company;
        var stageRows = await db.Set<OnboardingStageDefinition>()
            .AsNoTracking()
            .Where(s => (s.CompanyId == companyId || s.CompanyId == null) && s.DeletedAt == null)
            .OrderBy(s => s.Sequence)
            .ThenBy(s => s.Id)
            .ToListAsync(ct);

        var taskRows = await db.Set<OnboardingTaskTemplate>()
            .AsNoTracking()
            .Where(t => (t.CompanyId == companyId || t.CompanyId == null) && t.DeletedAt == null)
            .OrderBy(t => t.Sequence)
            .ToListAsync(ct);

        Stages = stageRows.Select(s => new StageWithTasks(
            s,
            taskRows.Where(t => t.StageDefinitionId == s.Id).ToList()
        )).ToList();
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, long? id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        await LoadDataAsync(ct);

        if (id.HasValue)
        {
            var stage = Stages.Select(s => s.Stage).FirstOrDefault(s => s.Id == id.Value);
            if (stage != null)
            {
                StageId = stage.Id;
                StageCode = stage.StageCode;
                StageName = stage.StageName;
                StageDescription = stage.Description;
                StageSequence = stage.Sequence;
                IsFinalStage = stage.IsFinalStage;
                IsActive = stage.IsActive;
            }
        }

        return Page();
    }

    public async Task<IActionResult> OnPostSaveStageAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();

        if (string.IsNullOrWhiteSpace(StageCode) || string.IsNullOrWhiteSpace(StageName))
        {
            ErrorMessage = "Stage code and stage name are required.";
            await LoadDataAsync(ct);
            return Page();
        }

        var companyId = security.Company;
        var now = DateTimeOffset.UtcNow;
        var actorId = security.Actor;

        if (StageId.HasValue && StageId.Value > 0)
        {
            var stage = await db.Set<OnboardingStageDefinition>()
                .FirstOrDefaultAsync(s => s.Id == StageId.Value && s.DeletedAt == null, ct);

            if (stage == null) return NotFound();

            stage.StageCode = StageCode.Trim().ToUpperInvariant();
            stage.StageName = StageName.Trim();
            stage.Description = StageDescription?.Trim();
            stage.Sequence = StageSequence;
            stage.IsFinalStage = IsFinalStage;
            stage.IsActive = IsActive;
            stage.UpdatedAt = now;
            stage.UpdatedBy = actorId;
        }
        else
        {
            var newStage = new OnboardingStageDefinition
            {
                CompanyId = companyId,
                StageCode = StageCode.Trim().ToUpperInvariant(),
                StageName = StageName.Trim(),
                Description = StageDescription?.Trim(),
                Sequence = StageSequence,
                IsFinalStage = IsFinalStage,
                IsActive = IsActive,
                CreatedAt = now,
                CreatedBy = actorId
            };
            db.Set<OnboardingStageDefinition>().Add(newStage);
        }

        await db.SaveChangesAsync(ct);
        Message = "Onboarding stage saved successfully.";
        return RedirectToPage(new { roleDashboard = Definition.Slug });
    }
}
