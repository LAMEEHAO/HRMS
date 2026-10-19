using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentRequisitionsModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    RecruitmentPipelineService pipeline) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public List<PipelineStageItem> PipelineStages { get; private set; } = [];
    public List<RequisitionRow> Rows { get; private set; } = [];

    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public sealed record RequisitionRow(
        long Id,
        string RequisitionNo,
        string PositionTitle,
        string DepartmentName,
        int Headcount,
        string? ReviewerName,
        string? ManagementApproverName,
        string HrStage,
        string Status,
        string Stage,
        string NextStep,
        DateTimeOffset CreatedAt,
        bool IsPendingMyHrReview,
        bool IsArchived);

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Requisitions, ct)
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
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "requisitions", ct);

        var actorId = security.Actor;
        var query = from r in db.Set<JobRequisition>().AsNoTracking()
                    join pos in db.Positions.AsNoTracking() on r.PositionId equals pos.Id into poss
                    from pos in poss.DefaultIfEmpty()
                    join dept in db.Departments.AsNoTracking() on r.DepartmentId equals dept.Id into depts
                    from dept in depts.DefaultIfEmpty()
                    join st in db.ReferenceValues.AsNoTracking() on r.StatusId equals st.Id into sts
                    from st in sts.DefaultIfEmpty()
                    join route in db.Set<RequisitionHrRoute>().AsNoTracking() on r.Id equals route.RequisitionId into routes
                    from route in routes.DefaultIfEmpty()
                    join revUser in db.Users.AsNoTracking() on route.ReviewerUserId equals revUser.Id into revUsers
                    from revUser in revUsers.DefaultIfEmpty()
                    join mgmtUser in db.Users.AsNoTracking() on route.ManagementUserId equals mgmtUser.Id into mgmtUsers
                    from mgmtUser in mgmtUsers.DefaultIfEmpty()
                    where r.CompanyId == companyId && r.DeletedAt == null
                    select new
                    {
                        r.Id,
                        r.RequisitionNo,
                        PositionTitle = pos != null ? pos.PositionTitle : "Unspecified Position",
                        DepartmentName = dept != null ? dept.DepartmentName : "Unspecified Dept",
                        r.Headcount,
                        ReviewerName = revUser != null ? revUser.Email : null,
                        ManagementApproverName = mgmtUser != null ? mgmtUser.Email : null,
                        HrStage = route != null ? route.Stage : "DRAFT",
                        ReviewerUserId = route != null ? route.ReviewerUserId : null,
                        StatusCode = st != null ? st.ValueCode : "DRAFT",
                        StatusName = st != null ? st.ValueName : "Draft",
                        r.CreatedAt,
                        r.ArchivedAt
                    };

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var s = Search.Trim().ToLower();
            query = query.Where(x => x.RequisitionNo.ToLower().Contains(s) || x.PositionTitle.ToLower().Contains(s));
        }

        var filter = (Filter ?? "all").ToLowerInvariant();
        if (filter == "archived")
        {
            query = query.Where(x => x.ArchivedAt != null);
        }
        else
        {
            query = query.Where(x => x.ArchivedAt == null);

            if (filter == "needs-action")
            {
                query = query.Where(x => x.HrStage == "PENDING_HR" && (x.ReviewerUserId == actorId || Access.IsSystemAccount));
            }
            else if (filter == "pending-hr")
            {
                query = query.Where(x => x.HrStage == "PENDING_HR");
            }
            else if (filter == "pending-management")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL" || x.HrStage == "PENDING_MGMT");
            }
            else if (filter == "approved")
            {
                query = query.Where(x => x.StatusCode == "APPROVED");
            }
            else if (filter == "fulfilled")
            {
                query = query.Where(x => x.StatusCode == "FULFILLED");
            }
        }

        var items = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(ct);

        Rows = items.Select(x =>
        {
            var next = RecruitmentNextStep.ForRequisition(x.StatusCode, x.ReviewerName, 1, 1, x.ManagementApproverName);
            var isMyHr = x.HrStage == "PENDING_HR" && (x.ReviewerUserId == actorId || Access.IsSystemAccount);
            return new RequisitionRow(
                x.Id,
                x.RequisitionNo,
                x.PositionTitle,
                x.DepartmentName,
                x.Headcount,
                x.ReviewerName,
                x.ManagementApproverName,
                x.HrStage,
                x.StatusCode,
                next.Stage,
                next.NextStep,
                x.CreatedAt,
                isMyHr,
                x.ArchivedAt != null
            );
        }).ToList();

        return Page();
    }
}
