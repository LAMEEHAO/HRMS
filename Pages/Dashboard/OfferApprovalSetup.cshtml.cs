using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class OfferApprovalSetupModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public string CompanyName { get; private set; } = "";

    [BindProperty, ValidateNever]
    public OfferWorkflowConfigInput OfferWorkflowInput { get; set; } = new();

    public List<RecruitmentModel.Choice> EligibleOfferApproverUsers { get; private set; } = [];
    [TempData] public string? Message { get; set; }

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.OfferApprovalSetup, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Offers, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return Access != null;
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var companyId = security.Company;
        var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(c => c.Id == companyId, ct);
        CompanyName = company?.CompanyName ?? "";

        EligibleOfferApproverUsers = await (
            from u in db.Users.AsNoTracking()
            join a in db.UserCompanyAccesses.AsNoTracking() on u.Id equals a.UserId
            where a.CompanyId == companyId && u.IsActive && u.DeletedAt == null
            orderby u.Email
            select new RecruitmentModel.Choice(u.Id, u.Email)
        ).ToListAsync(ct);

        var activeWf = await db.Set<ApprovalWorkflowDefinition>()
            .AsNoTracking()
            .Where(w => w.CompanyId == companyId && w.ProcessCode == "JOB_OFFER" && w.DeletedAt == null && w.IsActive)
            .OrderByDescending(w => w.Id)
            .FirstOrDefaultAsync(ct)
            ?? await db.Set<ApprovalWorkflowDefinition>()
                .AsNoTracking()
                .Where(w => w.CompanyId == companyId && w.ProcessCode == "JOB_OFFER" && w.DeletedAt == null)
                .OrderByDescending(w => w.Id)
                .FirstOrDefaultAsync(ct);

        if (activeWf != null && OfferWorkflowInput.Steps.Count == 0)
        {
            var steps = await db.Set<ApprovalWorkflowStep>()
                .AsNoTracking()
                .Where(s => s.WorkflowDefinitionId == activeWf.Id && s.DeletedAt == null)
                .OrderBy(s => s.StepOrder)
                .ToListAsync(ct);

            OfferWorkflowInput.Id = activeWf.Id;
            OfferWorkflowInput.WorkflowName = activeWf.WorkflowName;
            OfferWorkflowInput.IsActive = activeWf.IsActive;
            OfferWorkflowInput.EffectiveFrom = activeWf.EffectiveFrom;
            OfferWorkflowInput.EffectiveTo = activeWf.EffectiveTo;
            OfferWorkflowInput.Steps = steps.Select(s => new OfferWorkflowStepInput
            {
                StepOrder = s.StepOrder,
                StepName = s.StepName,
                ApproverSelectionMethod = s.ApproverSelectionMethod,
                ApproverRoleCode = s.ApproverRoleCode,
                ApproverUserId = s.ApproverUserId,
                IsRequired = s.IsRequired
            }).ToList();
        }

        if (OfferWorkflowInput.Steps.Count == 0)
        {
            OfferWorkflowInput.WorkflowName = "Default Company Offer Approval";
            OfferWorkflowInput.IsActive = true;
            OfferWorkflowInput.Steps =
            [
                new OfferWorkflowStepInput { StepOrder = 1, StepName = "HR Review Approval", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "HR_MANAGER", IsRequired = true },
                new OfferWorkflowStepInput { StepOrder = 2, StepName = "Executive / Director Approval", ApproverSelectionMethod = "ROLE", ApproverRoleCode = "SUPER_ADMIN", IsRequired = false }
            ];
        }

        while (OfferWorkflowInput.Steps.Count < 5)
        {
            OfferWorkflowInput.Steps.Add(new OfferWorkflowStepInput
            {
                StepOrder = OfferWorkflowInput.Steps.Count + 1,
                StepName = "",
                ApproverSelectionMethod = "ROLE",
                ApproverRoleCode = "HR_MANAGER",
                IsRequired = false
            });
        }
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }

        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(string roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct) || !Access.CanEdit) return Forbid();

        try
        {
            if (OfferWorkflowInput.Steps != null)
            {
                foreach (var s in OfferWorkflowInput.Steps)
                {
                    s.MinSalaryThreshold = null;
                }
                OfferWorkflowInput.Steps = OfferWorkflowInput.Steps
                    .Where(s => !string.IsNullOrWhiteSpace(s.StepName) || s.ApproverUserId.HasValue || !string.IsNullOrWhiteSpace(s.ApproverRoleCode))
                    .ToList();
            }

            await service.SaveOfferApprovalWorkflowAsync(OfferWorkflowInput, ct);
            Message = "Job offer approval workflow configuration saved successfully.";
            return RedirectToPage(new { roleDashboard = Definition.Slug });
        }
        catch (Exception ex) when (ex is EmployeeRuleException or DbUpdateException)
        {
            db.ChangeTracker.Clear();
            ModelState.AddModelError("", ex is EmployeeRuleException ? ex.Message : "Workflow configuration could not be saved.");
            await LoadAsync(ct);
            return Page();
        }
    }
}
