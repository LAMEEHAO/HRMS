using HrmsLogin.Services.Localization;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record AppraisalRegister<T>(IReadOnlyList<T> Rows, int Total, int Page);
public sealed record AppraisalListRow(long Id, string Employee, string EmployeeNo, string Reviewer, string Cycle, string State, int Revision, bool Legacy, decimal? ReleasedScore, DateOnly? Due, string Version, long? AssignedHrId=null, string? HrFinalizer=null, string? FinalizedByName=null, DateTimeOffset? FinalizedAt=null)
{
    public long CycleId { get; init; }
    public long? OwnerEmployeeId { get; init; }
    public long? ReviewerEmployeeId { get; init; }
    public int GoalCount { get; init; }
    public bool NeedsSelfAssessment { get; init; }
    public bool HasSelfDraft { get; init; }
    public DateTimeOffset? SelfDraftSavedAt { get; init; }
    public decimal GoalWeight { get; init; }
    public string? CycleState { get; init; }
    public DateOnly? GoalsDue { get; init; }
    public DateOnly? SelfDue { get; init; }
    public DateOnly? ManagerDue { get; init; }
    public DateOnly? FinalizationDue { get; init; }
}
public sealed record StaffScorecardOptions(DateOnly Today, string? ReviewFilter, string? Sort, bool Descending, int PageSize, long? Department = null, long? Site = null);
public sealed record StaffScorecardFacet(string Stage, bool Overdue, int Count, bool Actionable = false);
public sealed record MyScorecardOverview(int Total, int Trackable, int Completed, int GoalsAgreed, decimal WeightAllocated,
    AppraisalListRow? Next, IReadOnlyList<AppraisalListRow> UpcomingDeadlines);
public sealed record AppraisalOrganisation(long DepartmentId, string Department, long SiteId, string Site);
public sealed record AppraisalPerson(long Id, string Name, string Number, bool Eligible, string Eligibility);
public sealed record AppraisalCycleRow(AppraisalCycle Cycle, int Participants, int Finalized, int AwaitingAcknowledgement);
public sealed record AppraisalTemplateRow(AppraisalFormVersion Version, string Code, string FormName);
public sealed record AppraisalObjectiveRow(AppraisalGoal Goal, AppraisalGoalVersion Version, string Owner, string? Branch)
{
    public AppraisalGoalVersion? PublishedDefinition { get; init; }
    public bool IsRateContribution { get; init; }
}
public sealed record LinkedSiteKpi(long CorporateGoalId, AppraisalObjectiveRow Objective, int ParentVersion, AppraisalKpiMeasurement? Measurement);
public sealed record AppraisalHistoryRow(string State, DateTimeOffset At, string? Reason)
{
    public string? StateCode { get; init; }
    public int? Revision { get; init; }
}
public sealed record AppraisalDetail(long Id, long EmployeeId, long ReviewerId, string Employee, string EmployeeNo, string Reviewer, string Cycle, string State, int Revision, bool Legacy, string Version,
    DateOnly? SelfDue, DateOnly? ManagerDue, DateOnly? FinalizationDue, string? SelfComments, string? ManagerComments, string? FinalFeedback, string? PrivateNote,
    decimal? ReleasedScore, DateTimeOffset? ReleasedAt, DateTimeOffset? AcknowledgedAt, IReadOnlyList<AppraisalCriterion> Criteria, IReadOnlyList<AppraisalFormSection> Sections,
    IReadOnlyList<AppraisalGoalVersion> Goals, IReadOnlyList<AppraisalReviewInput> SelfInputs, IReadOnlyList<AppraisalReviewInput> ManagerInputs,
    IReadOnlyList<AppraisalHistoryRow> History, IReadOnlyList<AppraisalScore> LegacyScores, IReadOnlyList<AppraisalReviewVersion> ReleasedVersions, long? AssignedHrId=null)
{
    public string? CycleState { get; init; }
    public DateOnly? GoalsDue { get; init; }
    public string? AssignedHrName { get; init; }
}
public sealed partial class AppraisalService
{
    private IQueryable<Appraisal> VisibleReviews(AppraisalActor actor)
    {
        var q = Reviews(actor.CompanyId); var slug = actor.Access.RouteSlug;
        if (AppraisalAuthorization.IsOwn(slug)) return q.Where(a => a.EmployeeId == actor.EmployeeId);
        if (!actor.Access.CanViewSensitive) return q.Where(a => false);
        if (AppraisalAuthorization.IsTeam(slug)) return q.Where(a => a.SupervisorId == actor.EmployeeId);
        if (slug == "staff-scorecard" && actor.Access.DataScope == "COMPANY") return q;
        return q.Where(a => false);
    }
    public async Task<(string? Route, int Pending)> AssignedAppraisalQueueAsync(CancellationToken ct)
    {
        var (route, tasks) = await AssignedAppraisalTasksAsync(ct);
        return (route, tasks.Count);
    }

    internal async Task<(string? Route, IReadOnlyList<AssignedWorkItem> Tasks)> AssignedAppraisalTasksAsync(CancellationToken ct)
    {
        var reviewers = new List<AppraisalActor>();
        foreach (var route in AppraisalAuthorization.AssignedAppraisalRoutes)
        {
            try { reviewers.Add(await AccessAsync(route, ct)); }
            catch (UnauthorizedAccessException) { }
        }
        var fallback = reviewers.FirstOrDefault()?.Access.RouteSlug;
        var reviewer = reviewers.FirstOrDefault(candidate => candidate.Access.CanViewSensitive && candidate.EmployeeId.HasValue);
        if (reviewer == null || !Enabled || !await ReadyAsync(ct)) return (fallback, []);

        var grants = reviewers.Where(candidate => candidate.Access.CanViewSensitive).Select(candidate => candidate.Access);
        var goalsRoute = grants.FirstOrDefault(access => access.CanApprove &&
            (access.CanDo("appraisal.goals.agree") || access.CanDo("appraisal.goals.return")))?.RouteSlug;
        var assessmentRoute = grants.FirstOrDefault(access => access.CanEdit)?.RouteSlug;
        if (goalsRoute == null && assessmentRoute == null) return (reviewer.Access.RouteSlug, []);

        var rows = await (from review in VisibleReviews(reviewer)
                          join cycle in Cycles(reviewer.CompanyId) on review.AppraisalCycleId equals cycle.Id
                          join employee in db.Employees on review.EmployeeId equals employee.Id
                          where employee.CompanyId == reviewer.CompanyId && employee.DeletedAt == null && employee.IsActive
                              && review.WorkflowVersion != 1 && review.EmployeeId != reviewer.EmployeeId &&
                              cycle.WorkflowState == "OPEN" &&
                              (goalsRoute != null && review.WorkflowState == "GOALS_PENDING" ||
                               assessmentRoute != null && review.WorkflowState == "MANAGER_REVIEW")
                          select new { review.Id, review.WorkflowState, employee.FullName, cycle.CycleName, cycle.GoalsDue, cycle.ManagerDue })
            .ToListAsync(ct);
        return (reviewer.Access.RouteSlug, rows.Select(row => new AssignedWorkItem(
            row.Id, row.WorkflowState == "GOALS_PENDING" ? goalsRoute! : assessmentRoute!,
            row.FullName, row.CycleName, row.WorkflowState == "GOALS_PENDING" ? row.GoalsDue : row.ManagerDue,
            row.WorkflowState == "GOALS_PENDING" ? "Review goals" : "Manager review")).ToArray());
    }

    public async Task<IReadOnlyList<AppraisalOrganisation>> RegisterOrganisationAsync(CancellationToken ct)
    {
        var actor = await AccessAsync("staff-scorecard", ct);
        return await (from review in VisibleReviews(actor)
                      join employee in db.Employees on review.EmployeeId equals employee.Id
                      where employee.CompanyId == actor.CompanyId
                      select new AppraisalOrganisation(employee.DepartmentId, employee.Department.DepartmentName,
                          employee.BranchId, employee.Branch.SiteName)).Distinct().ToListAsync(ct);
    }

    public async Task<(IReadOnlyList<AppraisalListRow> Rows, int Total)> ListAsync(string slug, string? search, long? cycle, string? state, int page, CancellationToken ct = default)
    {
        var result = await ReviewRegisterAsync(slug, search, cycle, state, page, null, false, ct);
        return (result.Rows, result.Total);
    }

    private bool CanSubmitSelfAssessment(AppraisalActor actor) =>
        Enabled && actor.Access.CanEdit && actor.Access.AllowedActions.Contains("appraisal.self.submit");

    public async Task<int> SelfAssessmentActionCountAsync(long? cycleId, CancellationToken ct)
    {
        var actor = await AccessAsync("self-assessment", ct);
        if (!CanSubmitSelfAssessment(actor)) return 0;

        return await (from review in VisibleReviews(actor)
                      join cycle in db.Set<AppraisalCycle>() on review.AppraisalCycleId equals cycle.Id
                      where review.WorkflowVersion != 1 && review.WorkflowState == "SELF_ASSESSMENT"
                          && cycle.WorkflowState == "OPEN" && (!cycleId.HasValue || cycle.Id == cycleId)
                      select review.Id).CountAsync(ct);
    }

    public async Task<(IReadOnlyList<AppraisalListRow> Rows, int Total, IReadOnlyList<StaffScorecardFacet> Facets)> ReviewRegisterAsync(
        string slug, string? search, long? cycle, string? state, int page, StaffScorecardOptions? options, bool includeFacets, CancellationToken ct)
    {
        var actor = await AccessAsync(slug, ct); var q = VisibleReviews(actor);
        var selfTasks = slug == "self-assessment";
        var canSubmitAssessment = selfTasks && CanSubmitSelfAssessment(actor);
        // Task menus exclude reviews that have no work for this participant yet.
        if (selfTasks) q = q.Where(a => a.WorkflowVersion != 1 && (a.WorkflowState == "SELF_ASSESSMENT" || a.WorkflowState == "MANAGER_REVIEW" || a.WorkflowState == "HR_REVIEW" || a.WorkflowState == "FINALIZED" || a.WorkflowState == "RELEASED" || a.WorkflowState == "ACKNOWLEDGED"));
        if (slug == "review-subordinates") q = q.Where(a => a.WorkflowVersion != 1 && (a.WorkflowState == "GOALS_PENDING" || a.WorkflowState == "MANAGER_REVIEW"));
        if (cycle.HasValue) q = q.Where(a => a.AppraisalCycleId == cycle);
        var own = AppraisalAuthorization.IsOwn(slug);
        var completed = await Status("COMPLETED", ct);
        var joined = from a in q
                     join e in db.Employees on a.EmployeeId equals e.Id
                     join r in db.Employees on a.SupervisorId equals r.Id
                     join c in db.Set<AppraisalCycle>() on a.AppraisalCycleId equals c.Id
                     select new
                     {
                         a, e, r, c,
                         NeedsSelfAssessment = canSubmitAssessment && a.WorkflowState == "SELF_ASSESSMENT" && c.WorkflowState == "OPEN",
                         Stage = a.WorkflowVersion == 1 ? "HISTORICAL" :
                             a.WorkflowState == "FINALIZED" && a.ReleasedAt.HasValue ? "RELEASED" : a.WorkflowState,
                         VisibleScore = (!own && a.EmployeeId != actor.EmployeeId) || a.ReleasedAt.HasValue ||
                             (a.WorkflowVersion == 1 && a.StatusId == completed) ? a.TotalScore : null,
                         Due = a.WorkflowVersion == 1 ? null :
                             a.WorkflowState == "GOAL_DRAFT" || a.WorkflowState == "GOALS_PENDING" ? c.GoalsDue :
                             a.WorkflowState == "SELF_ASSESSMENT" ? c.SelfDue :
                             a.WorkflowState == "MANAGER_REVIEW" ? c.ManagerDue :
                             a.WorkflowState == "HR_REVIEW" ? c.FinalizationDue : null
                     };
        if (slug == "staff-scorecard")
        {
            if (options?.Department is long department) joined = joined.Where(x => x.e.DepartmentId == department);
            if (options?.Site is long site) joined = joined.Where(x => x.e.BranchId == site);
        }
        if (options is null && !string.IsNullOrWhiteSpace(state)) joined = joined.Where(x => x.Stage == state);
        if (!string.IsNullOrWhiteSpace(search)) joined = joined.Where(x => x.e.FullName!.Contains(search) || x.e.EmployeeNo!.Contains(search) || x.c.CycleName.Contains(search));
        IReadOnlyList<StaffScorecardFacet> facets = [];
        if (options is not null)
        {
            var today = options.Today;
            var appraisalHub = slug == "my-appraisal";
            var personal = slug is "my-scorecard" or "my-appraisal";
            var editing = personal && Enabled && actor.Access.CanEdit;
            var submitGoals = editing && actor.Access.AllowedActions.Contains("appraisal.goals.submit");
            var submitSelf = editing && actor.Access.AllowedActions.Contains("appraisal.self.submit");
            var acknowledge = editing && actor.Access.AllowedActions.Contains("appraisal.acknowledge");
            if (includeFacets)
            {
                var groups = await joined.GroupBy(x => new { x.Stage, Overdue = x.Due.HasValue && x.Due.Value < today, x.c.WorkflowState })
                    .Select(g => new { g.Key.Stage, g.Key.Overdue, g.Key.WorkflowState, Count = g.Count() }).ToListAsync(ct);
                facets = groups.Select(g => new StaffScorecardFacet(g.Stage, g.Overdue, g.Count,
                    (!appraisalHub || g.WorkflowState == "OPEN") && (submitGoals && g.Stage == "GOAL_DRAFT" || submitSelf && g.Stage == "SELF_ASSESSMENT")
                    || acknowledge && g.Stage == "RELEASED" && (!appraisalHub || g.WorkflowState is "OPEN" or "CLOSED")
                    || canSubmitAssessment && g.Stage == "SELF_ASSESSMENT" && g.WorkflowState == "OPEN"))
                    .GroupBy(facet => new { facet.Stage, facet.Overdue, facet.Actionable })
                    .Select(group => new StaffScorecardFacet(group.Key.Stage, group.Key.Overdue, group.Sum(facet => facet.Count), group.Key.Actionable))
                    .ToList();
            }
            joined = options.ReviewFilter switch
            {
                "progress" => joined.Where(x => x.Stage != "CANCELLED" && x.Stage != "ACKNOWLEDGED" && x.Stage != "RELEASED" && x.Stage != "HISTORICAL"),
                "overdue" => joined.Where(x => x.Due < today),
                "completed" => joined.Where(x => x.Stage == "RELEASED" || x.Stage == "ACKNOWLEDGED"),
                "action" when selfTasks => joined.Where(x => x.NeedsSelfAssessment),
                "action" when personal => joined.Where(x =>
                    (!appraisalHub || x.c.WorkflowState == "OPEN") && (submitGoals && x.Stage == "GOAL_DRAFT" || submitSelf && x.Stage == "SELF_ASSESSMENT")
                    || acknowledge && x.Stage == "RELEASED" && (!appraisalHub || x.c.WorkflowState == "OPEN" || x.c.WorkflowState == "CLOSED")),
                "current" when appraisalHub => joined.Where(x => x.Stage != "HISTORICAL" && x.Stage != "CANCELLED"
                    && x.Stage != "ACKNOWLEDGED" && x.c.WorkflowState != "CLOSED"),
                _ => joined
            };
            if ((personal || selfTasks) && state == "GOALS") joined = joined.Where(x => x.Stage == "GOAL_DRAFT" || x.Stage == "GOALS_PENDING");
            else if (appraisalHub && state == "RELEASED") joined = joined.Where(x => x.Stage == "RELEASED" || x.Stage == "ACKNOWLEDGED");
            else if (selfTasks && state == "FINALIZED") joined = joined.Where(x => x.Stage == "RELEASED" || x.Stage == "ACKNOWLEDGED");
            else if (!string.IsNullOrWhiteSpace(state)) joined = joined.Where(x => x.Stage == state);
        }

        var ordered = (options?.Sort, options?.Descending) switch
        {
            ("assessment", _) when options is not null => joined.OrderByDescending(x => x.Due < options.Today)
                .ThenByDescending(x => x.NeedsSelfAssessment).ThenBy(x => x.Due == null).ThenBy(x => x.Due),
            ("employee", true) => joined.OrderByDescending(x => x.e.FullName),
            ("employee", _) => joined.OrderBy(x => x.e.FullName),
            ("cycle", true) => joined.OrderByDescending(x => x.c.CycleName),
            ("cycle", _) => joined.OrderBy(x => x.c.CycleName),
            ("stage", true) => joined.OrderByDescending(x => x.Stage),
            ("stage", _) => joined.OrderBy(x => x.Stage),
            ("deadline", true) => joined.OrderBy(x => x.Due == null).ThenByDescending(x => x.Due),
            ("deadline", _) => joined.OrderBy(x => x.Due == null).ThenBy(x => x.Due),
            ("result", true) => joined.OrderByDescending(x => x.VisibleScore),
            ("result", _) => joined.OrderBy(x => x.VisibleScore == null).ThenBy(x => x.VisibleScore),
            _ => joined.OrderByDescending(x => x.c.PeriodStart).ThenBy(x => x.e.FullName)
        };
        var pageSize = options?.PageSize ?? 25;
        var total = await joined.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + pageSize - 1) / pageSize));
        var showFinalizer = slug == "staff-scorecard";
        var data = await ordered.ThenBy(x => x.a.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.a.Id, x.e.FullName, x.e.EmployeeNo, Reviewer = x.r.FullName,
                x.a.EmployeeId, x.a.SupervisorId,
                CycleId = x.c.Id, x.c.CycleName, CycleState = x.c.WorkflowState, x.Stage,
                x.a.WorkflowState, x.a.ReviewRevision, x.a.WorkflowVersion, x.VisibleScore,
                x.c.GoalsDue, x.c.SelfDue, x.c.ManagerDue, x.c.FinalizationDue, x.a.RowVersion,
                x.NeedsSelfAssessment,
                AssignedHrId = showFinalizer ? x.a.AssignedHrEmployeeId : null,
                HrFinalizer = showFinalizer && x.a.AssignedHrEmployeeId.HasValue
                    ? db.Employees.Where(e => e.Id == x.a.AssignedHrEmployeeId &&
                        e.CompanyId == actor.CompanyId && e.DeletedAt == null)
                        .Select(e => e.FullName).FirstOrDefault()
                    : null
            }).ToListAsync(ct);
        var ids = data.Select(x => x.Id).ToList();
        var goalSummaries = await db.Set<AppraisalGoal>().AsNoTracking()
            .Where(g => g.CompanyId == actor.CompanyId && g.DeletedAt == null && g.AppraisalId.HasValue && ids.Contains(g.AppraisalId.Value))
            .Join(db.Set<AppraisalGoalVersion>(), g => g.CurrentVersionId, v => v.Id, (g, v) => new { g.AppraisalId, v.Weight })
            .GroupBy(g => g.AppraisalId).Select(g => new { Id = g.Key, Count = g.Count(), Weight = g.Sum(x => x.Weight) }).ToListAsync(ct);
        var drafts = new Dictionary<(long, int), DateTimeOffset?>();
        var draftIds = data.Where(row => row.NeedsSelfAssessment).Select(row => row.Id).ToArray();
        if (draftIds.Length > 0)
        {
            var savedInputs = await db.Set<AppraisalReviewInput>().AsNoTracking()
                .Where(input => draftIds.Contains(input.AppraisalId) && input.Phase == "SELF" && input.DeletedAt == null)
                .GroupBy(input => new { input.AppraisalId, input.Revision })
                .Select(group => new
                {
                    group.Key.AppraisalId,
                    group.Key.Revision,
                    SavedAt = group.Max(input => input.UpdatedBy == actor.UserId ? input.UpdatedAt ?? input.CreatedAt :
                        input.CreatedBy == actor.UserId ? (DateTimeOffset?)input.CreatedAt : null)
                })
                .ToListAsync(ct);
            drafts = savedInputs.ToDictionary(input => (input.AppraisalId, input.Revision), input => input.SavedAt);
        }
        return (data.Select(x => new AppraisalListRow(x.Id, x.FullName ?? Loc.T("Employee"), x.EmployeeNo ?? "", x.Reviewer ?? Loc.T("Unassigned"), x.CycleName, x.Stage, x.ReviewRevision, x.WorkflowVersion == 1,
            x.VisibleScore,
            x.WorkflowState switch { "GOAL_DRAFT" or "GOALS_PENDING" => x.GoalsDue, "SELF_ASSESSMENT" => x.SelfDue, "MANAGER_REVIEW" => x.ManagerDue, "HR_REVIEW" => x.FinalizationDue, _ => null }, Convert.ToBase64String(x.RowVersion), x.AssignedHrId, x.HrFinalizer) {
                CycleId = x.CycleId, CycleState = x.CycleState, NeedsSelfAssessment = x.NeedsSelfAssessment,
                OwnerEmployeeId = x.EmployeeId, ReviewerEmployeeId = x.SupervisorId,
                HasSelfDraft = drafts.ContainsKey((x.Id, x.ReviewRevision)),
                SelfDraftSavedAt = drafts.GetValueOrDefault((x.Id, x.ReviewRevision)),
                GoalCount = goalSummaries.FirstOrDefault(g => g.Id == x.Id)?.Count ?? 0,
                GoalWeight = goalSummaries.FirstOrDefault(g => g.Id == x.Id)?.Weight ?? 0,
                GoalsDue = x.GoalsDue, SelfDue = x.SelfDue, ManagerDue = x.ManagerDue, FinalizationDue = x.FinalizationDue
            }).ToList(), total, facets);
    }

    public async Task<MyScorecardOverview> MyScorecardOverviewAsync(DateOnly today, CancellationToken ct)
    {
        const string slug = "my-scorecard";
        var actor = await AccessAsync(slug, ct);
        var reviews = VisibleReviews(actor);
        var counts = await reviews.GroupBy(a => new { a.WorkflowVersion, a.WorkflowState, Released = a.ReleasedAt.HasValue })
            .Select(g => new { g.Key.WorkflowVersion, g.Key.WorkflowState, g.Key.Released, Count = g.Count() }).ToListAsync(ct);
        var total = counts.Sum(x => x.Count);
        var current = counts.Where(x => x.WorkflowState != "CANCELLED").Sum(x => x.Count);
        var trackable = counts.Where(x => x.WorkflowVersion != 1 && x.WorkflowState != "CANCELLED").Sum(x => x.Count);
        var completed = counts.Where(x => x.WorkflowVersion != 1 && x.Released).Sum(x => x.Count);
        var goals = await (from a in reviews
            join g in db.Set<AppraisalGoal>() on a.Id equals g.AppraisalId
            join v in db.Set<AppraisalGoalVersion>() on g.CurrentVersionId equals v.Id
            where g.CompanyId == actor.CompanyId && g.DeletedAt == null && a.WorkflowState != "CANCELLED"
            group v by a.WorkflowState into grouped
            select new { State = grouped.Key, Count = grouped.Count(), Weight = grouped.Sum(v => v.Weight) }).ToListAsync(ct);
        var next = total == 0 ? null : (await ReviewRegisterAsync(slug, null, null, null, 1,
            new(today, "action", "deadline", false, 1), false, ct)).Rows.FirstOrDefault();
        var deadlines = trackable == completed ? [] : (await ReviewRegisterAsync(slug, null, null, null, 1,
            new(today, "progress", "deadline", false, 3), false, ct)).Rows.Where(row => row.Due.HasValue).ToArray();
        return new(total, trackable, completed, goals.Where(x => x.State is not ("GOAL_DRAFT" or "GOALS_PENDING")).Sum(x => x.Count),
            current == 0 ? 0 : goals.Sum(x => x.Weight) / current, next, deadlines);
    }

    public Task<IReadOnlyDictionary<long, string>> MyScorecardFeedbackAsync(long[] ids, CancellationToken ct)
        => ReleasedManagerFeedbackAsync("my-scorecard", ids, ct);

    public async Task<IReadOnlyDictionary<long, string>> ReleasedManagerFeedbackAsync(string slug, long[] ids, CancellationToken ct)
    {
        if (slug is not ("my-scorecard" or "my-appraisal")) throw new UnauthorizedAccessException();
        if (ids.Length == 0) return new Dictionary<long, string>();
        var actor = await AccessAsync(slug, ct);
        var releasedResults = ReleasedResultVersions();
        var snapshots = await (from review in VisibleReviews(actor)
            where ids.Contains(review.Id)
            from version in releasedResults.Where(v => v.AppraisalId == review.Id)
                .OrderByDescending(v => v.Revision).ThenByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).Take(1)
            select new { review.Id, version.PayloadJson }).ToListAsync(ct);
        var feedback = new Dictionary<long, string>();
        foreach (var snapshot in snapshots)
        {
            using var document = System.Text.Json.JsonDocument.Parse(snapshot.PayloadJson);
            if (document.RootElement.TryGetProperty("payload", out var payload) &&
                payload.TryGetProperty("managerFeedback", out var comment) &&
                comment.ValueKind == System.Text.Json.JsonValueKind.String &&
                comment.GetString() is { } text && !string.IsNullOrWhiteSpace(text))
                feedback[snapshot.Id] = text;
        }
        return feedback;
    }
    public async Task<IReadOnlyList<AppraisalCycleRow>> CycleRowsAsync(string slug, CancellationToken ct = default, long? includeId = null)
    {
        var actor = await AccessAsync(slug, ct); var cycles = await Cycles(actor.CompanyId).AsNoTracking().OrderByDescending(c => c.PeriodStart).Take(100).ToListAsync(ct);
        if(includeId.HasValue&&!cycles.Any(c=>c.Id==includeId.Value))cycles.Add(await Cycle(includeId.Value,actor,ct));
        // Setup metadata only; this does not expose assessment narratives or scores.
        var counts = await Reviews(actor.CompanyId).GroupBy(a => a.AppraisalCycleId).Select(g => new { Id = g.Key, Total = g.Count(), Finalized = g.Count(a => a.WorkflowState == "FINALIZED" || a.WorkflowState == "RELEASED" || a.WorkflowState == "ACKNOWLEDGED"), Awaiting = g.Count(a => (a.WorkflowState == "FINALIZED" || a.WorkflowState == "RELEASED") && a.ReleasedAt.HasValue) }).ToListAsync(ct);
        return cycles.Select(c => { var n = counts.SingleOrDefault(x => x.Id == c.Id); return new AppraisalCycleRow(c, n?.Total ?? 0, n?.Finalized ?? 0, n?.Awaiting ?? 0); }).ToList();
    }
    internal async Task<AppraisalCycleRow> SetupCycleAsync(AppraisalActor actor, long cycleId, CancellationToken ct)
        => new(await Cycle(cycleId, actor, ct), 0, 0, 0);

    public async Task<IReadOnlyList<AppraisalListRow>> ParticipantsAsync(string slug, long cycleId, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct);
        if (slug != "appraisal-cycles") throw new UnauthorizedAccessException();
        _ = await Cycle(cycleId, actor, ct);
        var data = await (from a in Reviews(actor.CompanyId)
                          join e in db.Employees on a.EmployeeId equals e.Id
                          join r in db.Employees on a.SupervisorId equals r.Id
                          where a.AppraisalCycleId == cycleId
                          orderby e.FullName, a.Id
                          select new { a.Id, Name = e.FullName, e.EmployeeNo, Reviewer = r.FullName, a.WorkflowState, a.ReviewRevision, a.WorkflowVersion, a.RowVersion, a.EmployeeId, a.SupervisorId, a.AssignedHrEmployeeId, a.ReleasedAt, a.HrReviewedAt, HrName=db.Employees.Where(h=>h.Id==a.AssignedHrEmployeeId&&h.CompanyId==actor.CompanyId).Select(h=>h.FullName).FirstOrDefault(), ActualHr=(from u in db.Users join h in db.Employees on u.EmployeeId equals h.Id where u.Id==a.FinalizedBy&&h.CompanyId==actor.CompanyId select h.FullName).FirstOrDefault() }).Take(2000).ToListAsync(ct);
        return data.Select(x => new AppraisalListRow(x.Id, x.Name ?? Loc.T("Employee"), x.EmployeeNo ?? "", x.Reviewer ?? Loc.T("Reviewer"), "", x.WorkflowVersion == 1 ? "HISTORICAL" : AppraisalTransitions.Stage(x.WorkflowState, x.ReleasedAt), x.ReviewRevision, x.WorkflowVersion == 1, null, null, Convert.ToBase64String(x.RowVersion),x.AssignedHrEmployeeId,x.HrName,x.ActualHr,x.HrReviewedAt ?? x.ReleasedAt){OwnerEmployeeId=x.EmployeeId,ReviewerEmployeeId=x.SupervisorId}).ToList();
    }
    public async Task<IReadOnlyList<AppraisalTemplateRow>> TemplatesAsync(string slug, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct);
        return await (from v in db.Set<AppraisalFormVersion>().AsNoTracking()
                      join f in db.Set<AppraisalForm>().AsNoTracking() on v.AppraisalFormId equals f.Id
                      where f.CompanyId == actor.CompanyId && f.DeletedAt == null && v.DeletedAt == null
                      orderby f.FormName, v.VersionNo descending
                      select new AppraisalTemplateRow(v, f.FormCode, f.FormName)).Take(200).ToListAsync(ct);
    }
    public async Task<(AppraisalFormVersion Version, IReadOnlyList<AppraisalFormSection> Sections, IReadOnlyList<AppraisalCriterion> Criteria, string Code)> TemplateDetailAsync(string slug, long id, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct); if (slug != "appraisal-cycles") throw new UnauthorizedAccessException(); var v = await Template(id, actor, ct);
        return (v, await db.Set<AppraisalFormSection>().AsNoTracking().Where(s => s.FormVersionId == v.Id).OrderBy(s => s.DisplayOrder).ToListAsync(ct),
            await db.Set<AppraisalCriterion>().AsNoTracking().Where(c => c.FormVersionId == v.Id).OrderBy(c => c.DisplayOrder).ToListAsync(ct),
            await db.Set<AppraisalForm>().Where(f => f.Id == v.AppraisalFormId && f.CompanyId == actor.CompanyId).Select(f => f.FormCode).SingleAsync(ct));
    }
    public async Task<IReadOnlyList<AppraisalPerson>> PeopleAsync(string slug, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct);
        if (slug is not ("appraisal-cycles" or "staff-scorecard" or "corporate-kpi" or "site-operational-kpi")) throw new UnauthorizedAccessException();
        return await db.Employees.AsNoTracking().Where(e => e.CompanyId == actor.CompanyId && e.DeletedAt == null).OrderBy(e => e.FullName).Select(e => new AppraisalPerson(e.Id, e.FullName ?? Loc.T("Employee"), e.EmployeeNo ?? "", e.IsActive && db.Users.Any(u => u.EmployeeId == e.Id && u.IsActive && u.DeletedAt == null && u.LockedAt == null),
            !e.IsActive ? "Inactive employee" : !db.Users.Any(u => u.EmployeeId == e.Id && u.IsActive && u.DeletedAt == null && u.LockedAt == null) ? "No active unlocked linked login" : "Linked account; reviewer permissions are checked on assignment")).Take(2000).ToListAsync(ct);
    }
    public async Task<IReadOnlyList<AppraisalObjectiveRow>> ObjectivesAsync(string slug, long? cycle, CancellationToken ct = default, bool allPublished = false, long? pinnedParentId = null)
    {
        var actor = await AccessAsync(slug, ct); var kind = slug == "corporate-kpi" ? "CORPORATE" : slug == "site-operational-kpi" ? "SITE" : null;
        return await (from g in db.Set<AppraisalGoal>().AsNoTracking()
                      from v in db.Set<AppraisalGoalVersion>().AsNoTracking()
                      where v.GoalId == g.Id && (v.Id == (kind == null || allPublished ? g.PublishedVersionId : g.CurrentVersionId)
                          || (allPublished && v.Id == pinnedParentId))
                      join e in db.Employees on g.OwnerEmployeeId equals e.Id
                      join branch in db.BranchSites on g.BranchId equals branch.Id into branches
                      from b in branches.DefaultIfEmpty()
                      where g.CompanyId == actor.CompanyId && g.DeletedAt == null && (cycle == null || g.CycleId == cycle) && (kind == null || allPublished ? g.Kind != "EMPLOYEE" && v.IsPublished && (g.ArchivedAt == null || v.Id == pinnedParentId) : g.Kind == kind)
                      orderby v.Id == pinnedParentId descending, g.CreatedAt descending
                      select new AppraisalObjectiveRow(g, v, e.FullName ?? Loc.T("Employee"), b == null ? null : b.SiteName)
                      { IsRateContribution = db.Set<AppraisalGoalVersion>().Any(parent => parent.Id ==
                          db.Set<AppraisalGoalVersion>().Where(p => p.Id == g.PublishedVersionId).Select(p => p.ParentVersionId).FirstOrDefault()
                          && parent.RollupMode == "RATE") }).Take(200).ToListAsync(ct);
    }
    internal async Task<Dictionary<string, int>> SetupCycleCountsAsync(AppraisalActor actor, CancellationToken ct)
        => await Cycles(actor.CompanyId).GroupBy(c => c.WorkflowState)
            .Select(g => new { State = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.State, g => g.Count, ct);

    private IQueryable<AppraisalFormVersion> SetupVersions(AppraisalActor actor)
        => from version in db.Set<AppraisalFormVersion>()
           join form in db.Set<AppraisalForm>() on version.AppraisalFormId equals form.Id
           where form.CompanyId == actor.CompanyId && form.DeletedAt == null && version.DeletedAt == null
           select version;

    internal async Task<Dictionary<string, int>> SetupTemplateCountsAsync(AppraisalActor actor, CancellationToken ct)
    {
        var groups = await SetupVersions(actor)
            .GroupBy(v => v.ScoringVersion == 1 ? "historical" : v.IsRetired ? "retired" : v.IsImmutable ? "published" : "draft")
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        return groups.ToDictionary(g => g.Status, g => g.Count);
    }

    internal async Task<Dictionary<long, (int Sections, decimal Weight, int Cycles)>> SetupTemplateMetadataAsync(
        AppraisalActor actor, long[] ids, CancellationToken ct)
    {
        if (ids.Length == 0) return [];
        var cycles = Cycles(actor.CompanyId);
        var versions = await SetupVersions(actor).Where(v => ids.Contains(v.Id))
            .Select(v => new
            {
                v.Id,
                Sections = db.Set<AppraisalFormSection>().Count(s => s.FormVersionId == v.Id),
                Weight = db.Set<AppraisalFormSection>().Where(s => s.FormVersionId == v.Id).Sum(s => (decimal?)s.Weight) ?? 0,
                Cycles = cycles.Count(c => c.TemplateVersionId == v.Id)
            }).ToListAsync(ct);
        return versions.ToDictionary(v => v.Id, v => (v.Sections, v.Weight, v.Cycles));
    }

    public async Task<AppraisalRegister<AppraisalCycleRow>> CycleRegisterAsync(string slug, string? search, string? state, int page, CancellationToken ct = default, long? cycleId = null)
    {
        var actor = await AccessAsync(slug, ct); if (slug != "appraisal-cycles") throw new UnauthorizedAccessException();
        var query = Cycles(actor.CompanyId).AsNoTracking();
        if (cycleId.HasValue) query = query.Where(c => c.Id == cycleId.Value);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(c => c.CycleName.Contains(search) || c.CycleCode.Contains(search));
        if (!string.IsNullOrWhiteSpace(state)) query = query.Where(c => c.WorkflowState == state);
        var total = await query.CountAsync(ct); page = Math.Clamp(page, 1, Math.Max(1, (total + 24) / 25));
        var data = await query.OrderByDescending(c => c.PeriodStart).ThenByDescending(c => c.Id).Skip((page - 1) * 25).Take(25).ToListAsync(ct);
        var ids = data.Select(c => c.Id).ToList();
        var counts = await Reviews(actor.CompanyId).Where(a => ids.Contains(a.AppraisalCycleId)).GroupBy(a => a.AppraisalCycleId).Select(g => new { Id = g.Key, Total = g.Count(), Finalized = g.Count(a => a.WorkflowState == "FINALIZED" || a.WorkflowState == "RELEASED" || a.WorkflowState == "ACKNOWLEDGED"), Awaiting = g.Count(a => (a.WorkflowState == "FINALIZED" || a.WorkflowState == "RELEASED") && a.ReleasedAt.HasValue) }).ToListAsync(ct);
        return new(data.Select(c => { var n = counts.SingleOrDefault(n => n.Id == c.Id); return new AppraisalCycleRow(c, n?.Total ?? 0, n?.Finalized ?? 0, n?.Awaiting ?? 0); }).ToList(), total, page);
    }
    public async Task<AppraisalRegister<AppraisalTemplateRow>> TemplateRegisterAsync(string slug, string? search, int page, CancellationToken ct = default, string? status = null)
    {
        var actor = await AccessAsync(slug, ct); if (slug != "appraisal-cycles") throw new UnauthorizedAccessException();
        var q = from v in db.Set<AppraisalFormVersion>().AsNoTracking()
                join f in db.Set<AppraisalForm>().AsNoTracking() on v.AppraisalFormId equals f.Id
                where f.CompanyId == actor.CompanyId && f.DeletedAt == null && v.DeletedAt == null && (search == null || search == "" || v.VersionName.Contains(search) || f.FormName.Contains(search) || f.FormCode.Contains(search))
                where status != "published" || (v.ScoringVersion != 1 && v.IsImmutable && !v.IsRetired)
                where status != "historical" || v.ScoringVersion == 1
                where status != "draft" || (v.ScoringVersion != 1 && !v.IsImmutable && !v.IsRetired)
                where status != "retired" || (v.ScoringVersion != 1 && v.IsRetired)
                orderby f.FormName, v.VersionNo descending, v.Id descending
                select new AppraisalTemplateRow(v, f.FormCode, f.FormName);
        var total = await q.CountAsync(ct); page = Math.Clamp(page, 1, Math.Max(1, (total + 24) / 25)); return new(await q.Skip((page - 1) * 25).Take(25).ToListAsync(ct), total, page);
    }
    public async Task<AppraisalRegister<AppraisalObjectiveRow>> ObjectiveRegisterAsync(string slug, long? cycle, string? search, int page, CancellationToken ct = default, bool archived = false)
    {
        var actor = await AccessAsync(slug, ct);
        var q = ObjectiveQuery(actor, cycle, search, null, archived);
        var total = await q.CountAsync(ct); page = Math.Clamp(page, 1, Math.Max(1, (total + 24) / 25)); return new(await q.Skip((page - 1) * 25).Take(25).ToListAsync(ct), total, page);
    }
    public async Task<AppraisalObjectiveRow> ObjectiveDetailAsync(string slug, long id, CancellationToken ct)
    {
        var actor = await AccessAsync(slug, ct);
        return await ObjectiveQuery(actor, null, null, id).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException();
    }

    private IQueryable<AppraisalObjectiveRow> ObjectiveQuery(AppraisalActor actor, long? cycle, string? search, long? id, bool archived = false)
    {
        var kind = actor.Access.RouteSlug switch
        {
            "corporate-kpi" => "CORPORATE",
            "site-operational-kpi" => "SITE",
            _ => throw new UnauthorizedAccessException()
        };
        return from g in db.Set<AppraisalGoal>().AsNoTracking()
                join v in db.Set<AppraisalGoalVersion>().AsNoTracking() on g.CurrentVersionId equals v.Id
                join published in db.Set<AppraisalGoalVersion>().AsNoTracking() on g.PublishedVersionId equals published.Id into publishedVersions
                from published in publishedVersions.DefaultIfEmpty()
                join e in db.Employees on g.OwnerEmployeeId equals e.Id
                join branch in db.BranchSites on g.BranchId equals branch.Id into branches
                from b in branches.DefaultIfEmpty()
                where g.CompanyId == actor.CompanyId && g.Kind == kind && g.DeletedAt == null && (cycle == null || g.CycleId == cycle) && (search == null || search == "" || v.Title.Contains(search) || e.FullName!.Contains(search))
                where id != null ? g.Id == id : (g.ArchivedAt != null) == archived
                orderby g.CreatedAt descending, g.Id descending
                select new AppraisalObjectiveRow(g, v, e.FullName ?? Loc.T("Employee"), b == null ? null : b.SiteName) { PublishedDefinition = published,
                    IsRateContribution = published != null && db.Set<AppraisalGoalVersion>()
                        .Any(parent => parent.Id == published.ParentVersionId && parent.RollupMode == "RATE") };
    }

    public async Task<IReadOnlyList<LinkedSiteKpi>?> LinkedSiteKpisAsync(long companyId, long[] corporateIds, CancellationToken ct)
    {
        AppraisalActor siteActor;
        try { siteActor = await AccessAsync("site-operational-kpi", ct); }
        catch (UnauthorizedAccessException) { return null; }
        if (siteActor.CompanyId != companyId) return null;
        if (corporateIds.Length == 0) return [];

        return await (from site in db.Set<AppraisalGoal>().AsNoTracking()
                      join version in db.Set<AppraisalGoalVersion>().AsNoTracking()
                          on (site.PublishedVersionId ?? site.CurrentVersionId) equals version.Id
                      join parentVersion in db.Set<AppraisalGoalVersion>().AsNoTracking()
                          on version.ParentVersionId equals parentVersion.Id
                      join parent in db.Set<AppraisalGoal>().AsNoTracking() on parentVersion.GoalId equals parent.Id
                      join owner in db.Employees on site.OwnerEmployeeId equals owner.Id
                      join branch in db.BranchSites on site.BranchId equals branch.Id into branches
                      from branch in branches.DefaultIfEmpty()
                      where site.CompanyId == companyId && site.Kind == "SITE" && site.DeletedAt == null
                          && parent.CompanyId == companyId && parent.Kind == "CORPORATE" && parent.DeletedAt == null
                          && parent.CycleId == site.CycleId && corporateIds.Contains(parent.Id)
                          && version.DeletedAt == null && parentVersion.IsPublished && parentVersion.DeletedAt == null
                      orderby version.Title, site.Id
                      select new LinkedSiteKpi(parent.Id,
                          new AppraisalObjectiveRow(site, version, owner.FullName ?? Loc.T("Employee"), branch == null ? null : branch.SiteName),
                          parentVersion.VersionNo,
                          db.Set<AppraisalKpiMeasurement>().AsNoTracking().Where(m => m.GoalVersionId == version.Id)
                              .OrderByDescending(m => m.Id).FirstOrDefault())).ToListAsync(ct);
    }
    public async Task<AppraisalDetail> DetailAsync(string slug, long id, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct); var a = await Review(id, actor, ct); var own = AppraisalAuthorization.IsOwn(slug) || actor.EmployeeId == a.EmployeeId; var cycle = await Cycle(a.AppraisalCycleId, actor, ct);
        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == a.EmployeeId, ct); var reviewer = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == a.SupervisorId, ct);
        var legacy = a.WorkflowVersion == 1; var legacyReleased = legacy && a.StatusId == await Status("COMPLETED", ct);
        var released = !own || (!legacy && a.ReleasedAt.HasValue) || legacyReleased;
        var inputs = await db.Set<AppraisalReviewInput>().AsNoTracking().Where(x => x.AppraisalId == a.Id && x.Revision == a.ReviewRevision && x.DeletedAt == null && (x.Phase == "SELF" || !own)).ToListAsync(ct);
        var history = await (from h in db.Set<AppraisalStatusHistory>().AsNoTracking()
                             join v in db.ReferenceValues on h.NewStatusId equals v.Id
                             where h.AppraisalId == id
                             orderby h.ChangedAt descending, h.Id descending
                             select new AppraisalHistoryRow(v.ValueName, h.ChangedAt, h.Remarks) { StateCode = v.ValueCode })
            .Take(100).ToListAsync(ct);
        if (slug == "my-appraisal" && !legacy && a.ReviewRevision > 1 && history.Count > 0)
            await IncludeHistoryRevisionsAsync(a.Id, history, ct);
        var versions = db.Set<AppraisalReviewVersion>().AsNoTracking().Where(v => v.AppraisalId == id);
        if (own)
            versions = ReleasedResultVersions().Where(v => v.AppraisalId == id)
                .Concat(versions.Where(v => v.Kind == "ACKNOWLEDGEMENT"));
        var snapshots = await versions.OrderByDescending(v => v.Revision)
            .ThenByDescending(v => v.CreatedAt).Take(100).ToListAsync(ct);
        var finalizerName = slug == "staff-scorecard" && a.AssignedHrEmployeeId is long finalizerId
            ? await db.Employees.AsNoTracking()
                .Where(e => e.Id == finalizerId && e.CompanyId == actor.CompanyId && e.DeletedAt == null)
                .Select(e => e.FullName)
                .SingleOrDefaultAsync(ct)
            : null;
        return new(a.Id, a.EmployeeId, a.SupervisorId, employee.FullName ?? Loc.T("Employee"), employee.EmployeeNo ?? "", reviewer.FullName ?? Loc.T("Reviewer"), cycle.CycleName, legacy ? "HISTORICAL" : AppraisalTransitions.Stage(a.WorkflowState, a.ReleasedAt), a.ReviewRevision, legacy, Convert.ToBase64String(a.RowVersion), cycle.SelfDue, cycle.ManagerDue, cycle.FinalizationDue,
            a.EmployeeComments, !own ? a.SupervisorComments : null, released ? a.FinalFeedback : null, slug == "staff-scorecard" && actor.EmployeeId != a.EmployeeId && actor.Access.AllowedActions.Contains("appraisal.private_notes") ? a.HrComments : null,
            released ? a.TotalScore : null, a.ReleasedAt, a.AcknowledgedAt,
            await db.Set<AppraisalCriterion>().AsNoTracking().Where(c => c.FormVersionId == a.FormVersionId && c.DeletedAt == null).OrderBy(c => c.DisplayOrder).ToListAsync(ct),
            await db.Set<AppraisalFormSection>().AsNoTracking().Where(s => s.FormVersionId == a.FormVersionId && s.DeletedAt == null).OrderBy(s => s.DisplayOrder).ToListAsync(ct),
            await AgreedGoals(a, ct), inputs.Where(x => x.Phase == "SELF").ToList(), inputs.Where(x => x.Phase == "MANAGER").ToList(), history,
            legacy && released ? await db.Set<AppraisalScore>().AsNoTracking().Where(s => s.AppraisalId == id).ToListAsync(ct) : [], snapshots, a.AssignedHrEmployeeId) { CycleState = cycle.WorkflowState, GoalsDue = cycle.GoalsDue, AssignedHrName = finalizerName };
    }

    private IQueryable<AppraisalReviewVersion> ReleasedResultVersions()
    {
        var versions = db.Set<AppraisalReviewVersion>().AsNoTracking();
        return versions.Where(v => v.Kind == "FINAL" && (!v.RequiresRelease ||
            versions.Any(release => release.AppraisalId == v.AppraisalId &&
                release.Revision == v.Revision && release.Kind == "RELEASE")));
    }

    private async Task IncludeHistoryRevisionsAsync(long appraisalId, List<AppraisalHistoryRow> history, CancellationToken ct)
    {
        // Workflow transitions record their revision on the notification event. Older writes
        // stamped history first and the event immediately afterward.
        var start = history[^1].At;
        var end = history[0].At.AddSeconds(1);
        var changes = await db.NotificationEvents.AsNoTracking()
            .Where(e => e.EntityType == nameof(Appraisal) && e.EntityId == appraisalId && e.CreatedAt >= start && e.CreatedAt <= end)
            .Select(e => new { e.CreatedAt, e.State }).OrderBy(e => e.CreatedAt).ToListAsync(ct);
        for (var index = 0; index < history.Count; index++)
        {
            var entry = history[index];
            var nextTransition = index == 0 ? end : history[index - 1].At;
            var latest = entry.At.AddSeconds(1);
            var change = changes.FirstOrDefault(e => e.CreatedAt >= entry.At && e.CreatedAt <= latest
                && (index == 0 || e.CreatedAt < nextTransition));
            if (change?.State is not { } state) continue;

            var separator = state.IndexOf(':');
            if (separator > 0 && state[(separator + 1)..].Split(':', 2)[0] == entry.StateCode
                && int.TryParse(state.AsSpan(0, separator), out var revision) && revision > 0)
                history[index] = entry with { Revision = revision };
        }
    }
}
