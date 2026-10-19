using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentOffersModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    RecruitmentPipelineService pipeline) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public List<PipelineStageItem> PipelineStages { get; private set; } = [];

    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public sealed record OfferRow(
        long Id,
        string OfferNo,
        long ApplicationId,
        string CandidateName,
        string PositionTitle,
        decimal? BasicSalary,
        string StatusCode,
        string Stage,
        string NextStep,
        string ApprovalProgress,
        DateOnly OfferDate,
        DateOnly? ExpiryDate,
        DateTimeOffset? AcceptedAt,
        bool CanConvert,
        bool IsArchived);

    public List<OfferRow> Offers { get; private set; } = [];

    public bool CanPrepareOffer => Access.IsSystemAccount || Access.CanDo("offers.prepare") || Access.CanCreate;
    public bool CanSendOffer => Access.IsSystemAccount || Access.CanDo("offers.send") || Access.CanEdit;
    public bool CanApproveOffer => Access.IsSystemAccount || Access.CanDo("offers.approve") || Access.CanApprove;

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Offers, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, Filter, Search });
        }

        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "offers", ct);

        // Check if current user has employee conversion rights (requires employee-list Create + View sensitive)
        var empListAccess = await navigation.GetModuleAccessAsync(User, "employee-list", ct);
        var canConvertGeneral = Access.IsSystemAccount || (Access.CanDo("offers.convert_to_employee")
            && empListAccess != null && empListAccess.CanCreate && empListAccess.CanViewSensitive);

        var query = from o in db.Set<JobOffer>().AsNoTracking()
                    join a in db.Set<JobApplication>().AsNoTracking() on o.ApplicationId equals a.Id
                    join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into pers
                    from p in pers.DefaultIfEmpty()
                    join pos in db.Positions.AsNoTracking() on o.PositionId equals pos.Id into poss
                    from pos in poss.DefaultIfEmpty()
                    join st in db.ReferenceValues.AsNoTracking() on o.StatusId equals st.Id into sts
                    from st in sts.DefaultIfEmpty()
                    where a.AppliedCompanyId == companyId && o.DeletedAt == null && a.DeletedAt == null
                    select new
                    {
                        o.Id,
                        o.OfferNo,
                        o.ApplicationId,
                        CandidateName = p != null ? p.FullName : a.ApplicationNo,
                        PositionTitle = pos != null ? pos.PositionTitle : "Unspecified Position",
                        BasicSalary = Access.CanViewSensitive ? (decimal?)o.BasicSalary : null,
                        StatusCode = st != null ? st.ValueCode : "DRAFT",
                        StatusName = st != null ? st.ValueName : "Draft",
                        o.OfferDate,
                        o.ExpiryDate,
                        o.AcceptedAt,
                        IsConverted = a.ConvertedEmployeeId != null,
                        o.ArchivedAt
                    };

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var s = Search.Trim().ToLower();
            query = query.Where(x => x.OfferNo.ToLower().Contains(s) || x.CandidateName.ToLower().Contains(s) || x.PositionTitle.ToLower().Contains(s));
        }

        var filter = (Filter ?? "all").ToLowerInvariant();
        if (filter == "archived")
        {
            query = query.Where(x => x.ArchivedAt != null);
        }
        else
        {
            query = query.Where(x => x.ArchivedAt == null);
            if (filter == "pending-approval")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL" || x.StatusCode == "DRAFT");
            }
            else if (filter == "approved")
            {
                query = query.Where(x => x.StatusCode == "APPROVED");
            }
            else if (filter == "sent")
            {
                query = query.Where(x => x.StatusCode == "SENT");
            }
            else if (filter == "accepted")
            {
                query = query.Where(x => x.StatusCode == "ACCEPTED");
            }
            else if (filter == "declined")
            {
                query = query.Where(x => x.StatusCode == "DECLINED" || x.StatusCode == "REJECTED");
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL" || (x.StatusCode == "ACCEPTED" && !x.IsConverted));
            }
        }

        var items = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(ct);
        var offerIds = items.Select(x => x.Id).ToList();

        // Get approval task progress
        var approvalTasks = await db.Set<ApprovalTask>().AsNoTracking()
            .Where(t => offerIds.Contains(t.OfferId) && t.DeletedAt == null)
            .OrderBy(t => t.StepOrder)
            .ToListAsync(ct);

        var tasksByOffer = approvalTasks.GroupBy(t => t.OfferId).ToDictionary(g => g.Key, g => g.ToList());

        Offers = items.Select(x =>
        {
            tasksByOffer.TryGetValue(x.Id, out var tasks);
            var totalSteps = tasks?.Count ?? 0;
            var currentTask = tasks?.FirstOrDefault(t => t.Status == "PENDING");
            var currentStep = currentTask?.StepOrder ?? (totalSteps > 0 ? totalSteps : 1);
            var approver = currentTask != null ? (currentTask.AssignedRoleCode ?? "Approver") : null;

            var approvalProgress = totalSteps > 0
                ? (currentTask != null ? $"Step {currentStep} of {totalSteps} ({approver})" : "Approved")
                : "No workflow";

            var next = RecruitmentNextStep.ForOffer(x.StatusCode, currentStep, totalSteps, approver, "DELIVERED", x.AcceptedAt != null ? "ACCEPTED" : null);

            var canConvertRow = canConvertGeneral && x.AcceptedAt != null && !x.IsConverted;

            return new OfferRow(
                x.Id,
                x.OfferNo,
                x.ApplicationId,
                x.CandidateName,
                x.PositionTitle,
                x.BasicSalary,
                x.StatusCode,
                next.Stage,
                next.NextStep,
                approvalProgress,
                x.OfferDate,
                x.ExpiryDate,
                x.AcceptedAt,
                canConvertRow,
                x.ArchivedAt != null
            );
        }).ToList();

        return Page();
    }
}
