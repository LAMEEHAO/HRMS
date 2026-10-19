using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RequisitionApprovalSetupModel(HrmsDbContext db, RecruitmentService service, RecruitmentSecurity security, INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    [BindProperty] public long? Id { get; set; }
    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public long? DepartmentId { get; set; }
    [BindProperty] public long ReviewerId { get; set; }
    [BindProperty] public long? AlternateId { get; set; }
    [BindProperty] public bool IsActive { get; set; } = true;
    public bool Ready { get; private set; }
    public string CompanyName { get; private set; } = "";
    public List<RequisitionHrRule> Rules { get; private set; } = [];
    public List<RecruitmentModel.Choice> Departments { get; private set; } = [];
    public List<RecruitmentModel.Choice> Reviewers { get; private set; } = [];
    [TempData] public string? Message { get; set; }
    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;
        var access = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.RequisitionApprovalSetup, ct);
        if (access != null && access.CanEdit) return true;
        return await service.CanConfigureHrReviewAsync(ct);
    }
    public async Task<IActionResult> OnGetAsync(long? id, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        await LoadAsync(ct);
        if (id.HasValue)
        {
            var rule = Rules.SingleOrDefault(x => x.Id == id);
            if (rule == null) return NotFound();
            Id = rule.Id; RowVersion = Convert.ToBase64String(rule.RowVersion); DepartmentId = rule.DepartmentId;
            ReviewerId = rule.ReviewerUserId; AlternateId = rule.AlternateUserId; IsActive = rule.IsActive;
        }
        return Page();
    }
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();
        try
        {
            if (!ModelState.IsValid) throw new EmployeeRuleException("Review the highlighted fields.");
            var id = await service.SaveHrRuleAsync(Id, RowVersion, DepartmentId, ReviewerId, AlternateId, IsActive, ct);
            Message = "Approval route saved. Pending requests retain their existing assigned reviewers.";
            return RedirectToPage(new { roleDashboard = Definition.Slug, id });
        }
        catch (Exception e) when (e is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError(e is RecruitmentFieldRuleException f ? f.Field : "", e is EmployeeRuleException ? e.Message : "This rule changed. Reload before saving.");
            await LoadAsync(ct); return Page();
        }
    }
    private async Task LoadAsync(CancellationToken ct)
    {
        Ready = await service.HrReviewReadyAsync(ct);
        CompanyName = await db.Companies.Where(c => c.Id == security.Company).Select(c => c.CompanyName).SingleAsync(ct);
        Departments = await db.Departments.Where(d => d.CompanyId == security.Company && d.IsActive && d.DeletedAt == null).Select(d => new RecruitmentModel.Choice(d.Id, d.DepartmentName)).ToListAsync(ct);
        if (!Ready) return;
        Rules = await db.Set<RequisitionHrRule>().AsNoTracking().Where(x => x.CompanyId == security.Company && x.DeletedAt == null).OrderBy(x => x.DepartmentId).ToListAsync(ct);
        foreach (var id in await db.Users.Where(u => u.IsActive && u.DeletedAt == null).Select(u => u.Id).ToListAsync(ct))
            if (await security.EligibleHrReviewerAsync(id, ct)) Reviewers.Add(new(id, await service.ReviewerNameAsync(id, ct)));
    }
}
