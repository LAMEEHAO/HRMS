using HrmsLogin.Services.Localization;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record AppraisalRegister<T>(IReadOnlyList<T> Rows, int Total, int Page);
public sealed record AppraisalListRow(long Id, string Employee, string EmployeeNo, string Reviewer, string Cycle, string State, int Revision, bool Legacy, decimal? ReleasedScore, DateOnly? Due, string Version, long? AssignedHrId=null, string? HrFinalizer=null, string? FinalizedByName=null, DateTimeOffset? FinalizedAt=null)
{public long CycleId {get;init;} public long? OwnerEmployeeId {get;init;} public long? ReviewerEmployeeId {get;init;} public int GoalCount {get;init;} public decimal GoalWeight {get;init;} public string? CycleState { get; init; }}
public sealed record AppraisalPerson(long Id, string Name, string Number, bool Eligible, string Eligibility);
public sealed record AppraisalCycleRow(AppraisalCycle Cycle, int Participants, int Finalized, int AwaitingAcknowledgement);
public sealed record AppraisalTemplateRow(AppraisalFormVersion Version, string Code, string FormName);
public sealed record AppraisalObjectiveRow(AppraisalGoal Goal, AppraisalGoalVersion Version, string Owner, string? Branch)
{
    public AppraisalGoalVersion? PublishedDefinition { get; init; }
    public bool IsRateContribution { get; init; }
}
public sealed record LinkedSiteKpi(long CorporateGoalId, AppraisalObjectiveRow Objective, int ParentVersion, AppraisalKpiMeasurement? Measurement);
public sealed record AppraisalHistoryRow(string State, DateTimeOffset At, string? Reason);
public sealed record AppraisalDetail(long Id, long EmployeeId, long ReviewerId, string Employee, string EmployeeNo, string Reviewer, string Cycle, string State, int Revision, bool Legacy, string Version,
    DateOnly? SelfDue, DateOnly? ManagerDue, DateOnly? FinalizationDue, string? SelfComments, string? ManagerComments, string? FinalFeedback, string? PrivateNote,
    decimal? ReleasedScore, DateTimeOffset? ReleasedAt, DateTimeOffset? AcknowledgedAt, IReadOnlyList<AppraisalCriterion> Criteria, IReadOnlyList<AppraisalFormSection> Sections,
    IReadOnlyList<AppraisalGoalVersion> Goals, IReadOnlyList<AppraisalReviewInput> SelfInputs, IReadOnlyList<AppraisalReviewInput> ManagerInputs,
    IReadOnlyList<AppraisalHistoryRow> History, IReadOnlyList<AppraisalScore> LegacyScores, IReadOnlyList<AppraisalReviewVersion> ReleasedVersions, long? AssignedHrId=null)
{
    public string? CycleState { get; init; }
    public DateOnly? GoalsDue { get; init; }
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
    public async Task<(IReadOnlyList<AppraisalListRow> Rows, int Total)> ListAsync(string slug, string? search, long? cycle, string? state, int page, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct); var q = VisibleReviews(actor);
        // Task menus exclude reviews that have no work for this participant yet.
        if (slug == "self-assessment") q = q.Where(a => a.WorkflowVersion != 1 && (a.WorkflowState == "SELF_ASSESSMENT" || a.WorkflowState == "MANAGER_REVIEW" || a.WorkflowState == "HR_REVIEW" || a.WorkflowState == "FINALIZED" || a.WorkflowState == "ACKNOWLEDGED"));
        if (slug == "review-subordinates") q = q.Where(a => a.WorkflowVersion != 1 && (a.WorkflowState == "GOALS_PENDING" || a.WorkflowState == "MANAGER_REVIEW"));
        if (cycle.HasValue) q = q.Where(a => a.AppraisalCycleId == cycle);
        if (!string.IsNullOrWhiteSpace(state)) q = q.Where(a => a.WorkflowState == state);
        var joined = from a in q
                     join e in db.Employees on a.EmployeeId equals e.Id
                     join r in db.Employees on a.SupervisorId equals r.Id
                     join c in db.Set<AppraisalCycle>() on a.AppraisalCycleId equals c.Id
                     select new { a, e, r, c };
        if (!string.IsNullOrWhiteSpace(search)) joined = joined.Where(x => x.e.FullName!.Contains(search) || x.e.EmployeeNo!.Contains(search) || x.c.CycleName.Contains(search));
        var total = await joined.CountAsync(ct); page = Math.Clamp(page, 1, Math.Max(1, (total + 24) / 25));
        var data = await joined.OrderByDescending(x => x.c.PeriodStart).ThenBy(x => x.e.FullName).ThenBy(x => x.a.Id).Skip((page - 1) * 25).Take(25)
            .Select(x => new { x.a.Id, x.e.FullName, x.e.EmployeeNo, Reviewer = x.r.FullName, CycleId=x.c.Id, x.c.CycleName, CycleState = x.c.WorkflowState, x.a.WorkflowState, x.a.ReviewRevision, x.a.WorkflowVersion, x.a.TotalScore, x.a.ReleasedAt, x.a.StatusId, x.c.GoalsDue, x.c.SelfDue, x.c.ManagerDue, x.c.FinalizationDue, x.a.RowVersion }).ToListAsync(ct);
        var completed = await Status("COMPLETED", ct);
        var ids = data.Select(x => x.Id).ToList();
        var goalSummaries = await db.Set<AppraisalGoal>().AsNoTracking()
            .Where(g => g.CompanyId == actor.CompanyId && g.DeletedAt == null && g.AppraisalId.HasValue && ids.Contains(g.AppraisalId.Value))
            .Join(db.Set<AppraisalGoalVersion>(), g => g.CurrentVersionId, v => v.Id, (g, v) => new { g.AppraisalId, v.Weight })
            .GroupBy(g => g.AppraisalId).Select(g => new { Id = g.Key, Count = g.Count(), Weight = g.Sum(x => x.Weight) }).ToListAsync(ct);
        return (data.Select(x => new AppraisalListRow(x.Id, x.FullName ?? Loc.T("Employee"), x.EmployeeNo ?? "", x.Reviewer ?? Loc.T("Unassigned"), x.CycleName, x.WorkflowVersion == 1 ? "HISTORICAL" : x.WorkflowState, x.ReviewRevision, x.WorkflowVersion == 1,
            !AppraisalAuthorization.IsOwn(slug) || x.ReleasedAt.HasValue || (x.WorkflowVersion == 1 && x.StatusId == completed) ? x.TotalScore : null,
            x.WorkflowState switch { "GOAL_DRAFT" or "GOALS_PENDING" => x.GoalsDue, "SELF_ASSESSMENT" => x.SelfDue, "MANAGER_REVIEW" => x.ManagerDue, "HR_REVIEW" => x.FinalizationDue, _ => null }, Convert.ToBase64String(x.RowVersion)) { CycleId=x.CycleId, CycleState = x.CycleState, GoalCount = goalSummaries.FirstOrDefault(g => g.Id == x.Id)?.Count ?? 0, GoalWeight = goalSummaries.FirstOrDefault(g => g.Id == x.Id)?.Weight ?? 0 }).ToList(), total);
    }
    public async Task<IReadOnlyList<AppraisalCycleRow>> CycleRowsAsync(string slug, CancellationToken ct = default, long? includeId = null)
    {
        var actor = await AccessAsync(slug, ct); var cycles = await Cycles(actor.CompanyId).AsNoTracking().OrderByDescending(c => c.PeriodStart).Take(100).ToListAsync(ct);
        if(includeId.HasValue&&!cycles.Any(c=>c.Id==includeId.Value))cycles.Add(await Cycle(includeId.Value,actor,ct));
        // Setup metadata only; this does not expose assessment narratives or scores.
        var counts = await Reviews(actor.CompanyId).GroupBy(a => a.AppraisalCycleId).Select(g => new { Id = g.Key, Total = g.Count(), Finalized = g.Count(a => a.WorkflowState == "FINALIZED" || a.WorkflowState == "ACKNOWLEDGED"), Awaiting = g.Count(a => a.WorkflowState == "FINALIZED") }).ToListAsync(ct);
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
                          select new { a.Id, Name = e.FullName, e.EmployeeNo, Reviewer = r.FullName, a.WorkflowState, a.ReviewRevision, a.WorkflowVersion, a.RowVersion, a.EmployeeId, a.SupervisorId, a.AssignedHrEmployeeId, a.ReleasedAt, HrName=db.Employees.Where(h=>h.Id==a.AssignedHrEmployeeId&&h.CompanyId==actor.CompanyId).Select(h=>h.FullName).FirstOrDefault(), ActualHr=(from u in db.Users join h in db.Employees on u.EmployeeId equals h.Id where u.Id==a.FinalizedBy&&h.CompanyId==actor.CompanyId select h.FullName).FirstOrDefault() }).Take(2000).ToListAsync(ct);
        return data.Select(x => new AppraisalListRow(x.Id, x.Name ?? Loc.T("Employee"), x.EmployeeNo ?? "", x.Reviewer ?? Loc.T("Reviewer"), "", x.WorkflowVersion == 1 ? "HISTORICAL" : x.WorkflowState, x.ReviewRevision, x.WorkflowVersion == 1, null, null, Convert.ToBase64String(x.RowVersion),x.AssignedHrEmployeeId,x.HrName,x.ActualHr,x.ReleasedAt){OwnerEmployeeId=x.EmployeeId,ReviewerEmployeeId=x.SupervisorId}).ToList();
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
    public async Task<AppraisalRegister<AppraisalCycleRow>> CycleRegisterAsync(string slug, string? search, string? state, int page, CancellationToken ct = default)
    {
        var actor = await AccessAsync(slug, ct); if (slug != "appraisal-cycles") throw new UnauthorizedAccessException();
        var query = Cycles(actor.CompanyId).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(c => c.CycleName.Contains(search) || c.CycleCode.Contains(search));
        if (!string.IsNullOrWhiteSpace(state)) query = query.Where(c => c.WorkflowState == state);
        var total = await query.CountAsync(ct); page = Math.Clamp(page, 1, Math.Max(1, (total + 24) / 25));
        var data = await query.OrderByDescending(c => c.PeriodStart).ThenByDescending(c => c.Id).Skip((page - 1) * 25).Take(25).ToListAsync(ct);
        var ids = data.Select(c => c.Id).ToList();
        var counts = await Reviews(actor.CompanyId).Where(a => ids.Contains(a.AppraisalCycleId)).GroupBy(a => a.AppraisalCycleId).Select(g => new { Id = g.Key, Total = g.Count(), Finalized = g.Count(a => a.WorkflowState == "FINALIZED" || a.WorkflowState == "ACKNOWLEDGED"), Awaiting = g.Count(a => a.WorkflowState == "FINALIZED") }).ToListAsync(ct);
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
        var actor = await AccessAsync(slug, ct); var a = await Review(id, actor, ct); var own = AppraisalAuthorization.IsOwn(slug); var cycle = await Cycle(a.AppraisalCycleId, actor, ct);
        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == a.EmployeeId, ct); var reviewer = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == a.SupervisorId, ct);
        var legacy = a.WorkflowVersion == 1; var legacyReleased = legacy && a.StatusId == await Status("COMPLETED", ct);
        var released = !own || a.ReleasedAt.HasValue || legacyReleased;
        var inputs = await db.Set<AppraisalReviewInput>().AsNoTracking().Where(x => x.AppraisalId == a.Id && x.Revision == a.ReviewRevision && x.DeletedAt == null && (x.Phase == "SELF" || !own)).ToListAsync(ct);
        var history = await (from h in db.Set<AppraisalStatusHistory>().AsNoTracking() join v in db.ReferenceValues on h.NewStatusId equals v.Id where h.AppraisalId == id orderby h.ChangedAt descending, h.Id descending select new AppraisalHistoryRow(v.ValueName, h.ChangedAt, h.Remarks)).Take(100).ToListAsync(ct);
        var snapshots = await db.Set<AppraisalReviewVersion>().AsNoTracking().Where(v => v.AppraisalId == id && (own ? (v.Kind == "FINAL" || v.Kind == "ACKNOWLEDGEMENT") : true)).OrderByDescending(v => v.Revision).ThenByDescending(v => v.CreatedAt).Take(100).ToListAsync(ct);
        return new(a.Id, a.EmployeeId, a.SupervisorId, employee.FullName ?? Loc.T("Employee"), employee.EmployeeNo ?? "", reviewer.FullName ?? Loc.T("Reviewer"), cycle.CycleName, legacy ? "HISTORICAL" : a.WorkflowState, a.ReviewRevision, legacy, Convert.ToBase64String(a.RowVersion), cycle.SelfDue, cycle.ManagerDue, cycle.FinalizationDue,
            a.EmployeeComments, !own ? a.SupervisorComments : null, released ? a.FinalFeedback : null, slug == "staff-scorecard" && actor.EmployeeId != a.EmployeeId && actor.Access.AllowedActions.Contains("appraisal.private_notes") ? a.HrComments : null,
            released ? a.TotalScore : null, a.ReleasedAt, a.AcknowledgedAt,
            await db.Set<AppraisalCriterion>().AsNoTracking().Where(c => c.FormVersionId == a.FormVersionId && c.DeletedAt == null).OrderBy(c => c.DisplayOrder).ToListAsync(ct),
            await db.Set<AppraisalFormSection>().AsNoTracking().Where(s => s.FormVersionId == a.FormVersionId && s.DeletedAt == null).OrderBy(s => s.DisplayOrder).ToListAsync(ct),
            await AgreedGoals(a, ct), inputs.Where(x => x.Phase == "SELF").ToList(), inputs.Where(x => x.Phase == "MANAGER").ToList(), history,
            legacy && released ? await db.Set<AppraisalScore>().AsNoTracking().Where(s => s.AppraisalId == id).ToListAsync(ct) : [], snapshots, a.AssignedHrEmployeeId) { CycleState = cycle.WorkflowState, GoalsDue = cycle.GoalsDue };
    }
}
