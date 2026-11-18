using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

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

    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    public const int PageSize=25;
    public int TotalCount {get;private set;}
    public int TotalPages=>Math.Max(1,(int)Math.Ceiling(TotalCount/(double)PageSize));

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
        bool IsArchived,
        bool PreHireFormSubmitted = false,
        bool IsConverted = false,
        bool NeedsReplacement = false,
        string? StatusLabel = null);

    public List<OfferRow> Offers { get; private set; } = [];

    public bool CanPrepareOffer => Access.CanDo("offers.prepare");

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
            return RedirectToPage(new { roleDashboard = Definition.Slug, Filter, Search, PageNumber });
        }

        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "offers", ct);

        var canConvertGeneral = await RecruitmentConversionReadiness.CanConvertAsync(navigation,User,ct);
        var readyApplications = RecruitmentConversionReadiness.ReadyApplicationIds(db);
        var readyOffers = RecruitmentConversionReadiness.ReadyOfferIds(db);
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
                        o.ArchivedAt,
                        IsPreHireSubmitted = readyApplications.Contains(a.Id),
                        ReadyForConversion=readyOffers.Contains(o.Id),
                        IsLatest = !db.Set<JobOffer>().Any(later=>later.ApplicationId==a.Id&&later.DeletedAt==null&&later.Id>o.Id),
                        ApplicationOpen = a.ConvertedEmployeeId==null && a.ArchivedAt==null && db.ReferenceValues.Any(r=>r.Id==a.StatusId&&r.ValueCode=="OFFER")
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
            if (filter == "draft-pending")
            {
                query = query.Where(x => x.StatusCode == "DRAFT");
            }
            else if (filter == "pending-approval")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL");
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
                query = query.Where(x => x.StatusCode == "ACCEPTED" && !x.IsConverted);
            }
            else if (filter == "converted")
            {
                query = query.Where(x => x.IsConverted);
            }
            else if (filter == "declined")
            {
                query = query.Where(x => x.StatusCode == "DECLINED" || x.StatusCode == "REJECTED");
            }
            else if (filter == "expired")
            {
                query=query.Where(x=>x.StatusCode=="EXPIRED"&&!x.IsConverted);
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.StatusCode == "PENDING_APPROVAL"
                    || x.StatusCode == "DRAFT"
                    || x.StatusCode == "APPROVED"
                    || x.StatusCode == "RETURNED_FOR_REVISION"
                    || x.ReadyForConversion
                    || (x.IsLatest && x.ApplicationOpen && (x.StatusCode=="REJECTED"||x.StatusCode=="DECLINED"||x.StatusCode=="EXPIRED")));
            }
        }

        var pendingDraftOffers = new List<OfferRow>();
        var draftCount=0;
        var offerCount=await query.CountAsync(ct);
        TotalCount=offerCount;
        if (filter is "all" or "needs-action" or "draft-pending")
        {
            var offerStatusId = await db.ReferenceValues
                .Where(r => r.ReferenceType.TypeCode == "APPLICATION_STATUS" && r.ValueCode == "OFFER" && r.DeletedAt == null)
                .Select(r => (long?)r.Id)
                .FirstOrDefaultAsync(ct);

            if (offerStatusId.HasValue)
            {
                var draftNeededQuery = (
                    from a in db.Set<JobApplication>().AsNoTracking()
                    join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into pers
                    from p in pers.DefaultIfEmpty()
                    join pos in db.Positions.AsNoTracking() on a.AppliedPositionId equals pos.Id into poss
                    from pos in poss.DefaultIfEmpty()
                    join v in db.Set<JobVacancy>().AsNoTracking() on a.VacancyId equals v.Id into vacs
                    from v in vacs.DefaultIfEmpty()
                    where a.AppliedCompanyId == companyId
                        && a.StatusId == offerStatusId.Value
                        && a.DeletedAt == null && a.ArchivedAt == null
                        && !db.Set<JobOffer>().Any(o => o.ApplicationId == a.Id && o.DeletedAt == null)
                    select new
                    {
                        a.Id,
                        a.ApplicationNo,
                        CandidateName = p != null ? p.FullName : a.ApplicationNo,
                        PositionTitle = pos != null ? pos.PositionTitle : (v != null ? v.Title : "Unspecified Position"),
                        a.ApplicationDate
                    }
                );

                if (!string.IsNullOrWhiteSpace(Search)){
                    var search=Search.Trim().ToLower();
                    draftNeededQuery=draftNeededQuery.Where(x=>x.ApplicationNo.ToLower().Contains(search)||x.CandidateName.ToLower().Contains(search)||x.PositionTitle.ToLower().Contains(search));
                }
                draftCount=await draftNeededQuery.CountAsync(ct);
                TotalCount=offerCount+draftCount;PageNumber=Math.Clamp(PageNumber,1,TotalPages);
                var draftNeededApps=await draftNeededQuery.OrderByDescending(x=>x.Id).Skip((PageNumber-1)*PageSize).Take(PageSize).ToListAsync(ct);
                pendingDraftOffers = draftNeededApps.Select(a => new OfferRow(
                    0,
                    Loc.T("(Draft required)"),
                    a.Id,
                    a.CandidateName,
                    a.PositionTitle,
                    null,
                    "OFFER_PREPARATION",
                    "Offers",
                    Loc.T("Hiring decision: Offer · Prepare job offer"),
                    Loc.T("Not started"),
                    DateOnly.FromDateTime(a.ApplicationDate.DateTime),
                    null,
                    null,
                    false,
                    false
                )).ToList();
            }
        }

        PageNumber=Math.Clamp(PageNumber,1,TotalPages);
        var items = await query.OrderByDescending(x=>x.Id).Skip(Math.Max(0,(PageNumber-1)*PageSize-draftCount)).Take(PageSize-pendingDraftOffers.Count).ToListAsync(ct);
        var offerIds = items.Select(x => x.Id).ToList();

        // Get approval task progress
        var approvalTasks = await db.Set<ApprovalTask>().AsNoTracking()
            .Where(t => offerIds.Contains(t.OfferId) && t.DeletedAt == null)
            .OrderBy(t => t.StepOrder)
            .ToListAsync(ct);

        var tasksByOffer = approvalTasks.GroupBy(t => t.OfferId).ToDictionary(g => g.Key, g => g.ToList());

        var draftedOffers = items.Select(x =>
        {
            tasksByOffer.TryGetValue(x.Id, out var tasks);
            var totalSteps = tasks?.Count ?? 0;
            var currentTask = tasks?.FirstOrDefault(t => t.Status == "PENDING");
            var currentStep = currentTask?.StepOrder ?? (totalSteps > 0 ? totalSteps : 1);
            var approver = currentTask != null ? (currentTask.AssignedRoleCode ?? "Approver") : null;

            var approvalProgress = x.StatusCode is "REJECTED" or "RETURNED_FOR_REVISION" ? (x.StatusCode=="REJECTED"?Loc.T("Rejected"):Loc.T("Returned for revision")) : totalSteps switch
            {
                0 => Loc.T("No workflow"),
                1 => currentTask != null ? Loc.T("Step {0} of {1} ({2})", 1, 1, approver) : tasks!.All(t=>t.Status=="APPROVED")?Loc.T("Approved"):Loc.T("No pending approval"),
                _ => currentTask != null ? Loc.T("Step {0} of {1} ({2})", currentStep, totalSteps, approver) : tasks!.All(t=>t.Status=="APPROVED")?Loc.T("Approved"):Loc.T("No pending approval")
            };

            var isPreHireSubmitted = x.IsPreHireSubmitted;
            var next = RecruitmentNextStep.ForOffer(
                x.StatusCode,
                currentStep,
                totalSteps,
                approver,
                null,
                x.AcceptedAt != null ? "ACCEPTED" : null,
                preHireFormSubmitted: x.StatusCode=="ACCEPTED" ? x.ReadyForConversion : isPreHireSubmitted,
                isConverted: x.IsConverted);

            var canConvertRow = canConvertGeneral && x.ReadyForConversion;

            var displayStatusCode = RecruitmentOfferState.DisplayCode(x.StatusCode,isPreHireSubmitted,x.IsConverted);
            var displayStatusLabel = RecruitmentOfferState.DisplayLabel(x.StatusCode, displayStatusCode, x.StatusName);

            return new OfferRow(
                x.Id,
                x.OfferNo,
                x.ApplicationId,
                x.CandidateName,
                x.PositionTitle,
                x.BasicSalary,
                displayStatusCode,
                next.Stage,
                next.NextStep,
                approvalProgress,
                x.OfferDate,
                x.ExpiryDate,
                x.AcceptedAt,
                canConvertRow,
                x.ArchivedAt != null,
                isPreHireSubmitted,
                x.IsConverted,
                x.IsLatest && x.ApplicationOpen && RecruitmentOfferState.NeedsReplacement(x.StatusCode),
                displayStatusLabel
            );
        }).ToList();


        Offers = pendingDraftOffers.Concat(draftedOffers).ToList();

        return Page();
    }
}
