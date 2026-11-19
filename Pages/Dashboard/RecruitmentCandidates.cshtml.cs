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
    [BindProperty(SupportsGet = true)] public long? PositionId { get; set; }

    [BindProperty(SupportsGet=true)] public int PageNumber {get;set;}=1;
    public const int PageSize=25;
    public int TotalCount {get;private set;}
    public int TotalPages=>Math.Max(1,(int)Math.Ceiling(TotalCount/(double)PageSize));

    [TempData] public string? Message { get; set; }
    [TempData] public string? ErrorMessage { get; set; }

    public sealed record PositionOption(long Id, string Title);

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
        bool IsArchived,
        long? OfferId = null,
        bool CanConvert = false,
        long? InterviewId = null,
        string? StatusLabel = null);

    public List<CandidateRow> Candidates { get; private set; } = [];
    public bool CanOpenOffers {get;private set;}
    public bool CanOpenInterviews {get;private set;}
    public bool CanScheduleInterviews {get;private set;}
    public List<PositionOption> Positions { get; private set; } = [];

    public bool CanViewSensitiveContact => Access.IsSystemAccount || Access.CanViewSensitive;
    public bool CanRecordDecision => Access.CanDo("candidates.record_decision");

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
            return RedirectToPage(new { roleDashboard = Definition.Slug, Filter, Search, PositionId,PageNumber });
        }

        var companyId = security.Company;
        var readyApplications=RecruitmentConversionReadiness.ReadyApplicationIds(db);
        var readyOffers=RecruitmentConversionReadiness.ReadyOfferIds(db);
        var canConvertGeneral=await RecruitmentConversionReadiness.CanConvertAsync(navigation,User,ct);
        CanOpenOffers=RecruitmentStageAccess.HasCompanyScope(await navigation.GetRecruitmentAccessAsync(User,RecruitmentModuleSlugs.Offers,ct));
        var interviewAccess=await navigation.GetRecruitmentAccessAsync(User,RecruitmentModuleSlugs.Interviews,ct);
        CanOpenInterviews=RecruitmentStageAccess.HasCompanyScope(interviewAccess);
        CanScheduleInterviews=CanOpenInterviews&&interviewAccess!.CanCreate;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "candidates", ct);

        Positions = await db.Positions.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.DeletedAt == null)
            .OrderBy(p => p.PositionTitle)
            .Select(p => new PositionOption(p.Id, p.PositionTitle))
            .ToListAsync(ct);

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
                        a.ConvertedEmployeeId,
                        FullName = p != null ? p.FullName : a.ApplicationNo,
                        ReadyToConvert=readyApplications.Contains(a.Id),
                        ReadyLatestOffer=db.Set<JobOffer>().Where(o=>o.ApplicationId==a.Id&&o.DeletedAt==null).OrderByDescending(o=>o.Id).Select(o=>readyOffers.Contains(o.Id)).FirstOrDefault(),
                        LatestInterviewId=db.Set<ApplicationInterview>().Where(i=>i.ApplicationId==a.Id&&i.DeletedAt==null&&i.ArchivedAt==null).OrderByDescending(i=>i.Id).Select(i=>(long?)i.Id).FirstOrDefault(),
                        LatestOfferStatus=(from offer in db.Set<JobOffer>() join state in db.ReferenceValues on offer.StatusId equals state.Id where offer.ApplicationId==a.Id&&offer.DeletedAt==null orderby offer.Id descending select state.ValueCode).FirstOrDefault(),
                        NeedsInterviewDecision=db.Set<ApplicationInterview>().Any(i=>i.ApplicationId==a.Id&&i.DeletedAt==null&&i.ArchivedAt==null&&i.CancelledAt==null&&i.EvaluationsReleasedAt!=null&&!db.Set<ApplicationDecision>().Any(d=>d.InterviewId==i.Id&&d.DeletedAt==null)),
                        VacancyTitle = v != null ? v.Title : Loc.T("General Application"),
                        AppliedPositionId = (long?)a.AppliedPositionId,
                        VacancyPositionId = v != null ? (long?)v.PositionId : null,
                        PositionTitle = pos != null ? pos.PositionTitle : (v != null ? v.Title : "Unspecified Position"),
                        StatusCode = st != null ? st.ValueCode : "NEW",
                        StatusName = st != null ? st.ValueName : "New",
                        a.ApplicationDate,
                        a.ArchivedAt
                    };

        if (PositionId.HasValue && PositionId.Value > 0)
        {
            var pid = PositionId.Value;
            query = query.Where(x => x.AppliedPositionId == pid || (x.AppliedPositionId == null && x.VacancyPositionId == pid));
        }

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
                query = query.Where(x => x.StatusCode == "NEW" || x.StatusCode == "SCREENING");
            }
            else if (filter == "shortlisted")
            {
                query = query.Where(x => x.StatusCode == "SHORTLISTED"
                    && !db.Set<ApplicantFillUpForm>().Any(f => f.ApplicationId == x.Id && f.DeletedAt == null)
                    && !db.Set<ApplicationInterview>().Any(i => i.ApplicationId == x.Id && i.DeletedAt == null && i.CancelledAt == null));
            }
            else if (filter == "pre-hire-form" || filter == "fill-up-pending")
            {
                query = query.Where(x => x.StatusCode == "SHORTLISTED"
                    && !db.Set<ApplicationInterview>().Any(i => i.ApplicationId == x.Id && i.DeletedAt == null && i.CancelledAt == null)
                    && db.Set<ApplicantFillUpForm>().Any(f => f.ApplicationId == x.Id && f.DeletedAt == null
                        && (f.Status == "FILLUP_INVITED" || f.Status == "FILLUP_IN_PROGRESS" || f.Status == "SUBMITTED" || f.Status == "FILLUP_SUBMITTED" || f.Status == "FILLUP_CORRECTION_REQUIRED" || f.Status == "FORM_INVITED")));
            }
            else if (filter == "interview")
            {
                query = query.Where(x => (x.StatusCode == "INTERVIEW" || x.StatusCode == "READY_FOR_INTERVIEW"
                    || db.Set<ApplicationInterview>().Any(i => i.ApplicationId == x.Id && i.DeletedAt == null && i.CancelledAt == null))
                    && x.StatusCode != "OFFER"
                    && x.StatusCode != "HIRED"
                    && x.ConvertedEmployeeId == null
                    && x.StatusCode != "REJECTED"
                    && x.StatusCode != "WITHDRAWN"
                    && !db.Set<JobOffer>().Any(o => o.ApplicationId == x.Id && o.DeletedAt == null));
            }
            else if (filter == "offer")
            {
                query = query.Where(x => (x.StatusCode == "OFFER" || db.Set<JobOffer>().Any(o => o.ApplicationId == x.Id && o.DeletedAt == null))
                    && x.StatusCode != "HIRED"
                    && x.ConvertedEmployeeId == null
                    && x.StatusCode != "REJECTED"
                    && x.StatusCode != "WITHDRAWN");
            }
            else if (filter == "hired")
            {
                query = query.Where(x => x.StatusCode == "HIRED" || x.ConvertedEmployeeId != null);
            }
            else if (filter == "needs-action")
            {
                query = query.Where(x => x.StatusCode == "NEW"
                    || (x.StatusCode == "SHORTLISTED" && !db.Set<ApplicantFillUpForm>().Any(f => f.ApplicationId == x.Id && f.DeletedAt == null) && !db.Set<ApplicationInterview>().Any(i => i.ApplicationId == x.Id && i.DeletedAt == null && i.CancelledAt == null))
                    || x.StatusCode == "READY_FOR_INTERVIEW"
                    || (x.StatusCode == "SHORTLISTED" && !db.Set<ApplicationInterview>().Any(i => i.ApplicationId == x.Id && i.DeletedAt == null && i.CancelledAt == null)
                        && db.Set<ApplicantFillUpForm>().Any(f => f.ApplicationId == x.Id && f.DeletedAt == null && (f.Status == "SUBMITTED" || f.Status == "FILLUP_SUBMITTED")))
                    || (x.StatusCode=="INTERVIEW"&&x.NeedsInterviewDecision)
                    || (x.StatusCode=="OFFER"&&(x.LatestOfferStatus==null||x.LatestOfferStatus=="REJECTED"||x.LatestOfferStatus=="DECLINED"||x.LatestOfferStatus=="EXPIRED"||x.ReadyLatestOffer)));
            }
        }

        TotalCount=await query.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,TotalPages);
        var items = await query.OrderByDescending(x=>x.Id).Skip((PageNumber-1)*PageSize).Take(PageSize).ToListAsync(ct);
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

        var offerStatusIds = offerDict.Values.Select(o => o.StatusId).Distinct().ToList();
        var offerStatusRows = await db.ReferenceValues.AsNoTracking()
            .Where(r => offerStatusIds.Contains(r.Id))
            .Select(r => new { r.Id, r.ValueCode, r.ValueName })
            .ToListAsync(ct);
        var offerStatusCodeDict = offerStatusRows.ToDictionary(r => r.Id, r => r.ValueCode);
        var offerStatusNameDict = offerStatusRows.ToDictionary(r => r.Id, r => r.ValueName);

        var activeOfferIds = offerDict.Values.Select(o => o.Id).Distinct().ToList();
        var approvalTasks = await db.Set<ApprovalTask>().AsNoTracking()
            .Where(t => activeOfferIds.Contains(t.OfferId) && t.DeletedAt == null)
            .OrderBy(t => t.StepOrder)
            .ToListAsync(ct);
        var tasksByOffer = approvalTasks.GroupBy(t => t.OfferId).ToDictionary(g => g.Key, g => g.ToList());

        var interviewCounts = await db.Set<ApplicationInterview>().AsNoTracking()
            .Where(i => appIds.Contains(i.ApplicationId) && i.DeletedAt == null && i.CancelledAt==null && i.ArchivedAt==null)
            .GroupBy(i => i.ApplicationId)
            .Select(g => new { ApplicationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ApplicationId, x => x.Count, ct);

        Candidates = items.Select(x =>
        {
            formDict.TryGetValue(x.Id, out var form);
            offerDict.TryGetValue(x.Id, out var offer);
            var intCount = interviewCounts.GetValueOrDefault(x.Id, 0);

            var offStatusCode = offer != null ? offerStatusCodeDict.GetValueOrDefault(offer.StatusId, "DRAFT") : null;
            tasksByOffer.TryGetValue(offer?.Id ?? 0, out var tasks);
            var totalSteps = tasks?.Count ?? 0;
            var currentTask = tasks?.FirstOrDefault(t => t.Status == "PENDING");
            var currentStep = currentTask?.StepOrder ?? (totalSteps > 0 ? totalSteps : 1);
            var approver = currentTask != null ? (currentTask.AssignedRoleCode ?? "Approver") : null;
            var isPreHireSubmitted = x.ReadyToConvert;

            var next = RecruitmentNextStep.ForCandidate(
                x.StatusCode,
                form?.Status,
                form?.InvitedAt?.AddDays(7),
                intCount,
                0,
                0,
                offStatusCode,
                currentStep,
                totalSteps,
                approver,
                preHireFormSubmitted: offStatusCode=="ACCEPTED" ? x.ReadyLatestOffer : isPreHireSubmitted,
                isConverted:x.ConvertedEmployeeId!=null
            );

            if(x.NeedsInterviewDecision&&next.Stage=="Interviews")next=next with{NextStep=Loc.T("Interview evaluations released · Record hiring decision")};
            var displayStatusCode = x.StatusCode;
            if (x.StatusCode == "HIRED" || x.ConvertedEmployeeId!=null)
            {
                displayStatusCode = "HIRED";
            }
            else if (offer != null)
            {
                displayStatusCode=RecruitmentOfferState.DisplayCode(offStatusCode,isPreHireSubmitted,x.ConvertedEmployeeId!=null);
            }
            else if (x.StatusCode == "OFFER")
            {
                displayStatusCode = "OFFER_PREPARATION";
            }
            else if (intCount > 0 || x.StatusCode == "INTERVIEW")
            {
                displayStatusCode = "INTERVIEW";
            }
            else if (x.StatusCode == "SHORTLISTED" && form != null)
            {
                if (form.Status is "SUBMITTED" or "FILLUP_SUBMITTED") displayStatusCode = "SUBMITTED";
                else if (form.Status == "FILLUP_CORRECTION_REQUIRED") displayStatusCode = "CORRECTION_REQUIRED";
                else if (form.Status is "FILLUP_INVITED" or "FILLUP_IN_PROGRESS" or "FORM_INVITED") displayStatusCode = "FORM_INVITED";
            }

            var displayStatusLabel = offer != null && x.ConvertedEmployeeId == null && x.StatusCode != "HIRED"
                ? RecruitmentOfferState.DisplayLabel(offStatusCode, displayStatusCode, offerStatusNameDict.GetValueOrDefault(offer.StatusId))
                : null;

            var canConvertRow = canConvertGeneral && x.ReadyLatestOffer;

            return new CandidateRow(
                x.Id,
                x.ApplicationNo,
                x.FullName,
                null,
                x.VacancyTitle,
                x.PositionTitle,
                displayStatusCode,
                next.Stage,
                next.NextStep,
                x.ApplicationDate,
                x.ArchivedAt != null,
                offer?.Id,
                canConvertRow,
                x.LatestInterviewId,
                displayStatusLabel
            );
        }).ToList();

        return Page();
    }
}
