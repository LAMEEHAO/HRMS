using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Pages.Dashboard;

[Authorize]
public sealed class RecruitmentInterviewsModel(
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

    public sealed record InterviewRow(
        long Id,
        long ApplicationId,
        string CandidateName,
        string PositionTitle,
        int RoundNo,
        string InterviewMode,
        DateTimeOffset ScheduledStart,
        DateTimeOffset ScheduledEnd,
        string StatusCode,
        string Stage,
        string NextStep,
        int ScorecardCount,
        bool IsArchived,
        string TargetTab);

    public List<InterviewRow> Interviews { get; private set; } = [];

    private async Task<bool> AuthorizeAsync(CancellationToken ct)
    {
        Definition = (await navigation.GetDefinitionAsync(User, ct))!;
        if (Definition == null) return false;

        Access = (await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Interviews, ct)
            ?? await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.Canonical, ct))!;

        return RecruitmentStageAccess.HasCompanyScope(Access);
    }

    public async Task<IActionResult> OnGetAsync(string? roleDashboard, CancellationToken ct)
    {
        if (!await AuthorizeAsync(ct))
        {
            var myAccess = await navigation.GetModuleAccessAsync(User, RecruitmentModuleSlugs.MyInterviews, ct);
            if (myAccess != null)
            {
                return RedirectToPage("/Dashboard/MyInterviews", new { roleDashboard });
            }
            return Forbid();
        }

        if (string.IsNullOrWhiteSpace(roleDashboard) || !string.Equals(roleDashboard, Definition.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectToPage(new { roleDashboard = Definition.Slug, Filter, Search, PageNumber });
        }

        var companyId = security.Company;
        PipelineStages = await pipeline.GetPipelineStagesAsync(User, companyId, "interviews", ct);

        var query = from i in db.Set<ApplicationInterview>().AsNoTracking()
                    join a in db.Set<JobApplication>().AsNoTracking() on i.ApplicationId equals a.Id
                    join p in db.Set<ApplicantPersonalDetail>().AsNoTracking() on a.Id equals p.ApplicationId into pers
                    from p in pers.DefaultIfEmpty()
                    join pos in db.Positions.AsNoTracking() on a.AppliedPositionId equals pos.Id into poss
                    from pos in poss.DefaultIfEmpty()
                    join st in db.ReferenceValues.AsNoTracking() on i.StatusId equals st.Id into sts
                    from st in sts.DefaultIfEmpty()
                    where a.AppliedCompanyId == companyId && i.DeletedAt == null && a.DeletedAt == null
                    select new
                    {
                        i.Id,
                        i.ApplicationId,
                        CandidateName = p != null ? p.FullName : a.ApplicationNo,
                        PositionTitle = pos != null ? pos.PositionTitle : "Unspecified Position",
                        i.RoundNo,
                        InterviewMode = i.InterviewMode ?? "VIRTUAL",
                        i.ScheduledStart,
                        i.ScheduledEnd,
                        StatusCode = st != null ? st.ValueCode : "SCHEDULED",
                        StatusName = st != null ? st.ValueName : "Scheduled",
                        i.FeedbackLockedAt,
                        i.OnHoldAt,
                        i.ArchivedAt
                    };

        if (!string.IsNullOrWhiteSpace(Search))
        {
            var s = Search.Trim().ToLower();
            query = query.Where(x => x.CandidateName.ToLower().Contains(s) || x.PositionTitle.ToLower().Contains(s));
        }

        var filter = (Filter ?? "all").ToLowerInvariant();
        if (filter == "archived")
        {
            query = query.Where(x => x.ArchivedAt != null);
        }
        else
        {
            query = query.Where(x => x.ArchivedAt == null);
            if (filter == "scheduled")
            {
                query = query.Where(x => x.StatusCode == "SCHEDULED");
            }
            else if (filter == "pending-decision")
            {
                query = query.Where(x => x.StatusCode == "COMPLETED" && x.FeedbackLockedAt == null);
            }
            else if (filter == "completed")
            {
                query = query.Where(x => x.StatusCode == "COMPLETED" && x.FeedbackLockedAt != null);
            }
            else if (filter == "cancelled")
            {
                query = query.Where(x => x.StatusCode == "CANCELLED");
            }
            else if (filter == "needs-action")
            {
                var now = DateTimeOffset.UtcNow;
                query = query.Where(x => ((x.StatusCode == "SCHEDULED" || x.StatusCode == "RESCHEDULED") && x.ScheduledStart <= now)
                    || (x.StatusCode == "COMPLETED" && x.FeedbackLockedAt == null && x.OnHoldAt == null));
            }
        }

        TotalCount=await query.CountAsync(ct);PageNumber=Math.Clamp(PageNumber,1,TotalPages);
        var items = await query.OrderByDescending(x=>x.ScheduledStart).ThenByDescending(x=>x.Id).Skip((PageNumber-1)*PageSize).Take(PageSize).ToListAsync(ct);
        var interviewIds = items.Select(x => x.Id).ToList();

        var feedbackCounts = await db.Set<InterviewFeedback>().AsNoTracking()
            .Where(f => interviewIds.Contains(f.InterviewId) && f.DeletedAt == null && f.SubmittedAt != null)
            .GroupBy(f => f.InterviewId)
            .Select(g => new { InterviewId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.InterviewId, x => x.Count, ct);

        var requiredPanelCounts = await db.Set<ApplicationInterviewer>().AsNoTracking()
            .Where(p => interviewIds.Contains(p.InterviewId) && p.DeletedAt == null && p.WaivedAt == null)
            .GroupBy(p => p.InterviewId)
            .Select(g => new { InterviewId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.InterviewId, x => x.Count, ct);

        var decisionLabels = (await (
            from d in db.Set<ApplicationDecision>().AsNoTracking()
            join rv in db.ReferenceValues.AsNoTracking() on d.DecisionId equals rv.Id into rvs
            from rv in rvs.DefaultIfEmpty()
            where d.InterviewId != null && interviewIds.Contains(d.InterviewId.Value) && d.DeletedAt == null
            orderby d.DecidedAt descending, d.Id descending
            select new { InterviewId = d.InterviewId!.Value, Label = rv != null ? rv.ValueName : null })
            .ToListAsync(ct))
            .GroupBy(x => x.InterviewId)
            .ToDictionary(g => g.Key, g => g.First().Label);

        var utcNow = DateTimeOffset.UtcNow;
        Interviews = items.Select(x =>
        {
            var fbCount = feedbackCounts.GetValueOrDefault(x.Id, 0);
            var reqCount = Math.Max(1, requiredPanelCounts.GetValueOrDefault(x.Id, 0));
            var decisionRecorded = x.FeedbackLockedAt != null;
            var isOnHold = x.OnHoldAt != null;
            var outcomeLabel = decisionLabels.GetValueOrDefault(x.Id);

            var displayStatusCode = isOnHold
                ? "DECISION_ON_HOLD"
                : x.StatusCode == "COMPLETED" && !decisionRecorded
                    ? "PENDING_DECISION"
                    : (x.StatusCode is "SCHEDULED" or "RESCHEDULED") && x.ScheduledStart <= utcNow && fbCount < reqCount
                        ? "AWAITING_SCORECARD"
                        : x.StatusCode;

            var targetTab = displayStatusCode is "PENDING_DECISION" or "DECISION_ON_HOLD"
                ? "decision"
                : displayStatusCode == "AWAITING_SCORECARD"
                    ? "scorecard"
                    : "dossier";

            var next = RecruitmentNextStep.ForInterview(
                x.RoundNo,
                x.ScheduledStart.UtcDateTime,
                null,
                x.StatusCode,
                fbCount,
                reqCount,
                decisionRecorded: decisionRecorded,
                isOnHold: isOnHold,
                decisionOutcome: outcomeLabel);

            return new InterviewRow(
                x.Id,
                x.ApplicationId,
                x.CandidateName,
                x.PositionTitle,
                x.RoundNo,
                x.InterviewMode,
                x.ScheduledStart,
                x.ScheduledEnd,
                displayStatusCode,
                next.Stage,
                next.NextStep,
                fbCount,
                x.ArchivedAt != null,
                targetTab
            );
        }).ToList();

        return Page();
    }
}
