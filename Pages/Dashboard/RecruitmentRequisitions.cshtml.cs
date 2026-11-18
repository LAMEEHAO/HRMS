using HrmsLogin.Services.Localization;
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

    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    public const int PageSize=25;
    public int TotalCount {get;private set;}
    public int TotalPages=>Math.Max(1,(int)Math.Ceiling(TotalCount/(double)PageSize));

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
            return RedirectToPage(new { roleDashboard = Definition.Slug, Filter, Search, PageNumber });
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
                        ManagementUserId = route != null ? route.ManagementUserId : null,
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
                query = query.Where(x =>
                    (x.HrStage == "PENDING_HR" && (x.ReviewerUserId == actorId || Access.IsSystemAccount))
                    || ((x.HrStage == "PENDING_MANAGEMENT" || x.HrStage == "PENDING_MGMT") && (x.ManagementUserId == actorId || Access.IsSystemAccount))
                    || (x.StatusCode == "PENDING_APPROVAL" && Access.IsSystemAccount));
            }
            else if (filter == "pending-hr")
            {
                query = query.Where(x => x.HrStage == "PENDING_HR" || x.StatusCode == "PENDING_HR" || x.StatusCode == "PENDING_HR_REVIEW");
            }
            else if (filter == "pending-management")
            {
                query = query.Where(x => x.HrStage == "PENDING_MANAGEMENT" || x.HrStage == "PENDING_MGMT" || x.StatusCode == "PENDING_APPROVAL" || x.StatusCode == "PENDING_MANAGEMENT");
            }
            else if (filter == "approved")
            {
                query = query.Where(x => x.StatusCode == "APPROVED" || x.HrStage == "APPROVED");
            }
            else if (filter == "fulfilled")
            {
                query = query.Where(x => x.StatusCode == "FULFILLED");
            }
        }

        TotalCount=await query.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,TotalPages);
        var items = await query.OrderByDescending(x=>x.Id).Skip((PageNumber-1)*PageSize).Take(PageSize).ToListAsync(ct);

        Rows = items.Select(x =>
        {
            var lifecycleStatus = x.HrStage is "PENDING_MANAGEMENT" or "PENDING_MGMT"
                ? "PENDING_MANAGEMENT"
                : (x.HrStage == "PENDING_HR" ? "PENDING_HR_REVIEW" : x.StatusCode);
            var next = RecruitmentNextStep.ForRequisition(lifecycleStatus, x.ReviewerName, 1, 1, x.ManagementApproverName);
            var isMyAction = (x.HrStage == "PENDING_HR" && (x.ReviewerUserId == actorId || Access.IsSystemAccount))
                          || ((x.HrStage is "PENDING_MANAGEMENT" or "PENDING_MGMT") && (x.ManagementUserId == actorId || Access.IsSystemAccount));
            var stageDisplay = x.HrStage switch
            {
                "PENDING_HR" => Loc.T("Pending HR review"),
                "PENDING_MANAGEMENT" or "PENDING_MGMT" => Loc.T("Pending management approval"),
                "RETURNED" => Loc.T("Returned for changes"),
                "APPROVED" => Loc.T("Approved"),
                "REJECTED" => Loc.T("Rejected"),
                "CANCELLED" => Loc.T("Cancelled"),
                _ => Loc.T(x.StatusName ?? "")
            };
            return new RequisitionRow(
                x.Id,
                x.RequisitionNo,
                x.PositionTitle,
                x.DepartmentName,
                x.Headcount,
                x.ReviewerName,
                x.ManagementApproverName,
                x.HrStage,
                lifecycleStatus,
                stageDisplay,
                next.NextStep,
                x.CreatedAt,
                isMyAction,
                x.ArchivedAt != null
            );
        }).ToList();

        return Page();
    }
}
