using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentCandidatesModel(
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

    public sealed record CandidateRow(
        long Id,
        string ApplicationNo,
        string FullName,
        string? Email,
        string VacancyTitle,
        string PositionTitle,
        string StatusCode,
        string Stage,
        string NextStep,
        DateTimeOffset ApplicationDate,
        bool IsArchived);

    public List<CandidateRow> Candidates { get; private set; } = [];

    public bool CanViewSensitiveContact => Access.IsSystemAccount || Access.CanDo("candidates.view_sensitive_contact") || Access.CanViewSensitive;
    public bool CanRecordDecision => Access.IsSystemAccount || Access.CanDo("candidates.record_decision") || Access.CanEdit;
    public bool CanArchiveCandidate => Access.IsSystemAccount || Access.CanDo("candidates.archive") || Access.CanDelete;

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Candidates, ct)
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
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "candidates", ct);

        var query = from a in db.Set<JobApplication>().AsNoTracking()
                    join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into pers
                    from p in pers.DefaultIfEmpty()
                    join v in db.Set<JobVacancy>().AsNoTracking() on a.VacancyId equals v.Id into vacs
                    from v in vacs.DefaultIfEmpty()
                    join pos in db.Positions.AsNoTracking() on a.AppliedPositionId equals pos.Id into poss
                    from pos in poss.DefaultIfEmpty()
                    join st in db.ReferenceValues.AsNoTracking() on a.StatusId equals st.Id into sts
                    from st in sts.DefaultIfEmpty()
                    where a.AppliedCompanyId == companyId && a.DeletedAt == null
                    select new
                    {
                        a.Id,
                        a.ApplicationNo,
                        FullName = p != null ? p.FullName : a.ApplicationNo,
                        p.EncryptedNricOrPassport,
                        VacancyTitle = v != null ? v.Title : "General Application",
                        PositionTitle = pos != null ? pos.PositionTitle : (v != null ? v.Title : "Unspecified Position"),
                        StatusCode = st != null ? st.ValueCode : "NEW",
                        StatusName = st != null ? st.ValueName : "New",
                        a.ApplicationDate,
                        a.ArchivedAt
                    };

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var s = Search.Trim().ToLower();
            query = query.Where(x => x.FullName.ToLower().Contains(s) || x.ApplicationNo.ToLower().Contains(s) || x.PositionTitle.ToLower().Contains(s));
        }

        var filter = (Filter ?? "all").ToLowerInvariant();
        if (filter == "archived")
        {
            query = query.Where(x => x.ArchivedAt != null);
        }
        else
        {
            query = query.Where(x => x.ArchivedAt == null);
            if (filter == "screening")
            {
                query = query.Where(x => x.StatusCode == "NEW" || x.StatusCode == "SCREENING" || x.StatusCode == "SHORTLISTED");
            }
            else if (filter == "fill-up-pending")
            {
                query = query.Where(x => db.Set<ApplicantFillUpForm>().Any(f => f.ApplicationId == x.Id && f.DeletedAt == null && (f.Status == "FILLUP_INVITED" || f.Status == "FILLUP_IN_PROGRESS")));
            }
            else if (filter == "interview")
            {
                query = query.Where(x => x.StatusCode == "INTERVIEW" || x.StatusCode == "READY_FOR_INTERVIEW");
            }
            else if (filter == "offer")
            {
                query = query.Where(x => x.StatusCode == "OFFER" || db.Set<JobOffer>().Any(o => o.ApplicationId == x.Id && o.DeletedAt == null));
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.StatusCode == "NEW" || x.StatusCode == "READY_FOR_INTERVIEW" || db.Set<ApplicantFillUpForm>().Any(f => f.ApplicationId == x.Id && f.Status == "SUBMITTED"));
            }
        }

        var items = await query.OrderByDescending(x => x.Id).Take(100).ToListAsync(ct);
        var appIds = items.Select(x => x.Id).ToList();

        var formDict = await db.Set<ApplicantFillUpForm>().AsNoTracking()
            .Where(f => appIds.Contains(f.ApplicationId) && f.DeletedAt == null)
            .GroupBy(f => f.ApplicationId)
            .Select(g => g.OrderByDescending(f => f.Id).First())
            .ToDictionaryAsync(f => f.ApplicationId, f => f, ct);

        var offerDict = await db.Set<JobOffer>().AsNoTracking()
            .Where(o => appIds.Contains(o.ApplicationId) && o.DeletedAt == null)
            .GroupBy(o => o.ApplicationId)
            .Select(g => g.OrderByDescending(o => o.Id).First())
            .ToDictionaryAsync(o => o.ApplicationId, o => o, ct);

        var interviewCounts = await db.Set<ApplicationInterview>().AsNoTracking()
            .Where(i => appIds.Contains(i.ApplicationId) && i.DeletedAt == null)
            .GroupBy(i => i.ApplicationId)
            .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Count, ct);

        Candidates = items.Select(x =>
        {
            formDict.TryGetValue(x.Id, out var form);
            offerDict.TryGetValue(x.Id, out var offer);
            var intCount = interviewCounts.GetValueOrDefault(x.Id, 0);

            var next = RecruitmentNextStep.ForCandidate(
                x.StatusCode,
                form?.Status,
                form?.InvitedAt?.AddDays(7),
                intCount,
                0,
                0,
                offer != null ? "PENDING_APPROVAL" : null
            );

            return new CandidateRow(
                x.Id,
                x.ApplicationNo,
                x.FullName,
                null,
                x.VacancyTitle,
                x.PositionTitle,
                x.StatusCode,
                next.Stage,
                next.NextStep,
                x.ApplicationDate,
                x.ArchivedAt != null
            );
        }).ToList();

        return Page();
    }
}
