using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentVacanciesModel(
    HrmsDbContext db,
    RecruitmentService service,
    RecruitmentSecurity security,
    INavigationPermissionService navigation,
    RecruitmentPipelineService pipeline,
    RecruitmentSettings settings) : PageModel
{
    public RoleDashboardDefinition Definition { get; private set; } = null!;
    public ModuleAccess Access { get; private set; } = null!;
    public List<PipelineStageItem> PipelineStages { get; private set; } = [];

    [BindProperty(SupportsGet = true)] public string? Tab { get; set; } = "vacancies";
    [BindProperty(SupportsGet = true)] public string? Filter { get; set; }
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public string PublicApplicationUrl => settings.PublicUrl("");

    public sealed record VacancyRow(
        long Id,
        string VacancyCode,
        string Title,
        string PositionTitle,
        string DepartmentName,
        string? RequisitionNo,
        int Openings,
        int ApplicantCount,
        int ActivePostingsCount,
        string Status,
        string Stage,
        string NextStep,
        DateOnly OpeningDate,
        DateOnly? ClosingDate,
        bool IsArchived);

    public sealed record PostingRow(
        long Id,
        long VacancyId,
        string VacancyTitle,
        string PlatformName,
        string PostingUrl,
        string Status,
        DateOnly PostedDate,
        DateOnly? ExpiryDate);

    public sealed record InvitationRow(
        long Id,
        long ApplicationId,
        string CandidateName,
        string Purpose,
        DateTimeOffset ExpiresAt,
        DateTimeOffset? ConsumedAt,
        DateTimeOffset? RevokedAt,
        DateTimeOffset CreatedAt);

    public List<VacancyRow> Vacancies { get; private set; } = [];
    public List<PostingRow> Postings { get; private set; } = [];
    public List<InvitationRow> Invitations { get; private set; } = [];

    public bool CanPublishPosting => Access.IsSystemAccount || Access.CanDo("vacancies.publish_posting") || Access.CanEdit;
    public bool CanCloseVacancy => Access.IsSystemAccount || Access.CanDo("vacancies.close") || Access.CanEdit;

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Vacancies, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct)) return Forbid();

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, Tab, Filter, Search });
        }

        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "vacancies", ct);

        var currentTab = (Tab ?? "vacancies").ToLowerInvariant();
        if (currentTab == "postings")
        {
            var postingsQuery = from p in db.Set<JobPosting>().AsNoTracking()
                                join v in db.Set<JobVacancy>().AsNoTracking() on p.VacancyId equals v.Id
                                join rv in db.ReferenceValues.AsNoTracking() on p.PlatformId equals rv.Id into rvs
                                from rv in rvs.DefaultIfEmpty()
                                where v.CompanyId == companyId && p.DeletedAt == null && v.DeletedAt == null
                                orderby p.Id descending
                                select new PostingRow(
                                    p.Id,
                                    p.VacancyId,
                                    v.Title,
                                    rv != null ? rv.ValueName : "Platform",
                                    p.AdUrl ?? "",
                                    p.Status,
                                    p.PostedDate,
                                    p.ExpiryDate
                                );
            Postings = await postingsQuery.Take(100).ToListAsync(ct);
        }
        else if (currentTab == "invitations")
        {
            var invitationsQuery = from inv in db.Set<ApplicationInvitation>().AsNoTracking()
                                   join a in db.Set<JobApplication>().AsNoTracking() on inv.ApplicationId equals a.Id
                                   join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into pers
                                   from p in pers.DefaultIfEmpty()
                                   where a.AppliedCompanyId == companyId && inv.DeletedAt == null && a.DeletedAt == null
                                   orderby inv.Id descending
                                   select new InvitationRow(
                                       inv.Id,
                                       inv.ApplicationId,
                                       p != null ? p.FullName : a.ApplicationNo,
                                       inv.Purpose,
                                       inv.ExpiresAt,
                                       inv.ConsumedAt,
                                       inv.RevokedAt,
                                       inv.CreatedAt
                                   );
            Invitations = await invitationsQuery.Take(100).ToListAsync(ct);
        }
        else
        {
            var query = from v in db.Set<JobVacancy>().AsNoTracking()
                        join pos in db.Positions.AsNoTracking() on v.PositionId equals pos.Id into poss
                        from pos in poss.DefaultIfEmpty()
                        join dept in db.Departments.AsNoTracking() on pos.DepartmentId equals dept.Id into depts
                        from dept in depts.DefaultIfEmpty()
                        join req in db.Set<JobRequisition>().AsNoTracking() on v.RequisitionId equals req.Id into reqs
                        from req in reqs.DefaultIfEmpty()
                        join st in db.ReferenceValues.AsNoTracking() on v.StatusId equals st.Id into sts
                        from st in sts.DefaultIfEmpty()
                        where v.CompanyId == companyId && v.DeletedAt == null
                            && (v.RequisitionId == null || req != null && req.CompanyId == companyId && req.DeletedAt == null
                                && db.ReferenceValues.Any(status => status.Id == req.StatusId
                                    && (status.ValueCode == "APPROVED" || status.ValueCode == "FULFILLED")))
                        select new
                        {
                            v.Id,
                            v.VacancyCode,
                            v.Title,
                            PositionTitle = pos != null ? pos.PositionTitle : "Unspecified Position",
                            DepartmentName = dept != null ? dept.DepartmentName : "Unspecified Dept",
                            RequisitionNo = req != null ? req.RequisitionNo : null,
                            v.Openings,
                            StatusCode = st != null ? st.ValueCode : "OPEN",
                            v.OpeningDate,
                            v.ClosingDate,
                            v.ArchivedAt
                        };

            if (!string.IsNullOrWhiteSpace(Search))
            {
                var s = Search.Trim().ToLower();
                query = query.Where(x => x.VacancyCode.ToLower().Contains(s) || x.Title.ToLower().Contains(s));
            }

            var filter = (Filter ?? "all").ToLowerInvariant();
            if (filter == "archived")
            {
                query = query.Where(x => x.ArchivedAt != null);
            }
            else
            {
                query = query.Where(x => x.ArchivedAt == null);
                if (filter == "draft")
                {
                    query = query.Where(x => x.StatusCode == "DRAFT");
                }
                else if (filter == "open")
                {
                    query = query.Where(x => x.StatusCode == "OPEN");
                }
                else if (filter == "closed")
                {
                    query = query.Where(x => x.StatusCode == "CLOSED" || x.StatusCode == "CANCELLED");
                }
            }

            var items = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(ct);
            var vacancyIds = items.Select(x => x.Id).ToList();

            var applicantCounts = await db.Set<JobApplication>().AsNoTracking()
                .Where(a => vacancyIds.Contains(a.VacancyId) && a.DeletedAt == null)
                .GroupBy(a => a.VacancyId)
                .Select(g => new { VacancyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.VacancyId, x => x.Count, ct);

            var activePostingCounts = await db.Set<JobPosting>().AsNoTracking()
                .Where(p => vacancyIds.Contains(p.VacancyId) && p.DeletedAt == null && p.Status == "ACTIVE")
                .GroupBy(p => p.VacancyId)
                .Select(g => new { VacancyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.VacancyId, x => x.Count, ct);

            Vacancies = items.Select(x =>
            {
                var appCount = applicantCounts.GetValueOrDefault(x.Id, 0);
                var postCount = activePostingCounts.GetValueOrDefault(x.Id, 0);
                var next = RecruitmentNextStep.ForVacancy(x.RequisitionNo, appCount, postCount, x.StatusCode);

                return new VacancyRow(
                    x.Id,
                    x.VacancyCode,
                    x.Title,
                    x.PositionTitle,
                    x.DepartmentName,
                    x.RequisitionNo,
                    x.Openings,
                    appCount,
                    postCount,
                    x.StatusCode,
                    next.Stage,
                    next.NextStep,
                    x.OpeningDate,
                    x.ClosingDate,
                    x.ArchivedAt != null
                );
            }).ToList();
        }

        return Page();
    }
}
