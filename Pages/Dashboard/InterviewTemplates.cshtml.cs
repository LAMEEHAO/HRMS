using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class InterviewTemplatesModel(HrmsDbContext db, RecruitmentService service, RecruitmentSecurity security, INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    [BindProperty, ValidateNever] public InterviewTemplateInput Input { get; set; } = new();
    public List<InterviewScorecardTemplate> Templates { get; private set; } = [];
    public List<RecruitmentModel.Choice> Positions { get; private set; } = [];
    public List<RecruitmentModel.Choice> Vacancies { get; private set; } = [];
    [TempData] public string? Message { get; set; }

    private async Task AuthorizeAsync(CancellationToken ct)
    {
        Access = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.InterviewTemplatesSetup, ct)
            ?? await security.AccessAsync(RecruitmentModuleSlugs.Tools, ct);

        if (Access == null || (!Access.CanApprove && !Access.IsSystemAccount))
            throw new EmployeeRuleException(Loc.T("Recruitment Tools approval access is required."));

        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        Response.Headers.CacheControl = "no-store";
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Templates = await db.Set<InterviewScorecardTemplate>().AsNoTracking()
            .Where(t => t.CompanyId == security.Company && t.DeletedAt == null)
            .OrderBy(t => t.Name).ToListAsync(ct);
        Positions = await db.Positions.Where(p => p.CompanyId == security.Company && p.DeletedAt == null)
            .OrderBy(p => p.PositionTitle)
            .Select(p => new RecruitmentModel.Choice(p.Id, p.PositionTitle)).ToListAsync(ct);
        Vacancies = await db.Set<JobVacancy>().Where(v => v.CompanyId == security.Company && v.DeletedAt == null)
            .OrderBy(v => v.Title)
            .Select(v => new RecruitmentModel.Choice(v.Id, v.Title)).ToListAsync(ct);
    }

    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        try { await AuthorizeAsync(ct); } catch (EmployeeRuleException) { return Forbid(); }
        await LoadAsync(ct);
        if (id.HasValue)
        {
            var t = Templates.SingleOrDefault(t => t.Id == id);
            if (t == null) return NotFound();
            Input = new()
            {
                Id = t.Id,
                RowVersion = Convert.ToBase64String(t.RowVersion),
                Name = t.Name,
                PositionId = t.PositionId,
                VacancyId = t.VacancyId,
                RoundNo = t.RoundNo,
                IsActive = t.IsActive,
                Criteria = InterviewScorecards.Read<InterviewCriterion>(t.CriteriaJson)
            };
        }
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try { await AuthorizeAsync(ct); } catch (EmployeeRuleException) { return Forbid(); }
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException(Loc.T("Review the highlighted fields."));
            var id = await service.SaveInterviewTemplateAsync(Input, ct);
            Message = Loc.T("Template saved. Existing rounds keep their original criteria.");
            return RedirectToPage(new { roleDashboard = Definition.Slug, id });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (ex is InterviewValidationException validation)
                foreach (var error in validation.Errors) ModelState.AddModelError("Input." + error.Field, error.Message);
            else
                ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : Loc.T("The template changed or its name is already used. Reload and try again."));
            if (Input.Criteria.Count == 0) Input.Criteria = InterviewScorecards.DefaultCriteria();
            foreach (var criterion in Input.Criteria)
                while (criterion.Anchors.Count < 5) criterion.Anchors.Add("");
            await LoadAsync(ct);
            return Page();
        }
    }
}
