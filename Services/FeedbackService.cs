using HrmsLogin.Services.Localization;
using System.Data;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;
public sealed record FeedbackAnswer(int? Rating, string? Comment);
public sealed record FeedbackRating(string Perspective, decimal Rating);
public sealed record FeedbackPerson(long Id, string Name, long? SuperiorId);
public sealed record FeedbackRoundParticipant(long RoundId, long EmployeeId, string Name);
public sealed record FeedbackRoundCount(long Id, int Total, int Submitted);
public sealed record EmployeeFeedback(string RoundName, string Kind, string RatingsJson, string Strengths, string Development)
{
    public long CycleId { get; init; }
    public string CycleName { get; init; } = "";
    public bool Standalone { get; init; }
    public DateTimeOffset? ReleasedAt { get; init; }
}
public sealed record CycleFeedbackTotals(int Rounds, int Assigned, int Submitted, int Released);
public sealed record CycleFeedbackProgress(long RoundId, string Name, string State, DateOnly Due, long EmployeeId, int Assigned, int Submitted, bool Released);

public sealed class FeedbackTask
{
    public FeedbackAssignment Assignment { get; init; } = null!;
    public FeedbackRound Round { get; init; } = null!;
    public string Employee { get; init; } = "";
    public string Reviewer { get; init; } = "";
    public string? CycleName { get; init; }
}
public sealed class FeedbackService(
    HrmsDbContext db,
    AppraisalAuthorization authorization,
    IHrmsAuditWriter audit,
    ICompanyTimeService time,
    IMemoryCache? cache = null,
    IOptions<NavigationOptions>? navigationOptions = null)
{
    public static readonly string[] Perspectives = ["PEER", "MANAGER", "DIRECT_REPORT", "COLLABORATOR"];
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json)!;
    public async Task<AppraisalActor> Access(string slug, CancellationToken ct)
    {
        var actor = await authorization.DemandAsync(slug, ct);
        if (AppraisalAuthorization.FeedbackSlugs.Contains(slug) && !await db.Employees.AnyAsync(e => e.Id == actor.EmployeeId && e.CompanyId == actor.CompanyId && e.IsActive && e.DeletedAt == null, ct))
            throw new UnauthorizedAccessException();
        return actor;
    }
    public Task<int> Pending(CancellationToken ct) => Pending(ct, skipReadyCheck: false);

    public async Task<int> Pending(CancellationToken ct, bool skipReadyCheck)
    {
        var tasks = await PendingFeedbackQueryAsync(ct, skipReadyCheck);
        return tasks is null ? 0 : await tasks.CountAsync(ct);
    }

    internal async Task<IReadOnlyList<AssignedWorkItem>> AssignedFeedbackTasksAsync(CancellationToken ct)
    {
        var tasks = await PendingFeedbackQueryAsync(ct, skipReadyCheck: false);
        return tasks is null ? [] : await tasks.ToListAsync(ct);
    }

    private async Task<IQueryable<AssignedWorkItem>?> PendingFeedbackQueryAsync(CancellationToken ct, bool skipReadyCheck)
    {
        if (!db.CompanyAuthorizationEnabled || (!skipReadyCheck && !await Ready(ct))) return null;
        var access = await authorization.PendingFeedbackAccessAsync(ct);
        if (access is not { } actor || actor.Kinds.Length == 0) return null;
        return from assignment in db.Set<FeedbackAssignment>()
               join round in db.Set<FeedbackRound>() on assignment.RoundId equals round.Id
               join employee in db.Employees on assignment.EmployeeId equals employee.Id
               where round.CompanyId == actor.CompanyId && employee.CompanyId == actor.CompanyId && actor.Kinds.Contains(round.Kind)
                   && round.State == "OPEN" && assignment.ReviewerId == actor.EmployeeId && assignment.SubmittedAt == null
               select new AssignedWorkItem(assignment.Id,
                   round.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews",
                   employee.FullName, round.Name, round.DueDate, round.Kind == "PEER" ? "Peer feedback" : "360° Feedback");
    }
    public async Task Denied(long id, string operation, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        audit.Record("FeedbackAccessDenied", AuditAction.Update, id, "Feedback operation denied", new { operation });
        await db.SaveChangesAsync(ct);
    }
    public async Task<List<FeedbackSummary>> Summaries(long roundId, CancellationToken ct)
    {
        await Round(roundId, ct);
        return await db.Set<FeedbackSummary>().AsNoTracking().Where(s => s.RoundId == roundId).ToListAsync(ct);
    }
    public async Task<List<AppraisalCycle>> Cycles(CancellationToken ct, bool includeClosed = false)
    {
        var actor = await Hr("view", ct);
        return await db.Set<AppraisalCycle>().AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.DeletedAt == null && c.WorkflowVersion == 2 && (includeClosed || c.IsActive) && (includeClosed || c.WorkflowState != "CLOSED")).OrderByDescending(c => c.PeriodStart).ToListAsync(ct);
    }
    public async Task<bool> Ready(CancellationToken ct)
    {
        var cacheSeconds = navigationOptions?.Value.CacheSeconds ?? 60;
        const string cacheKey = "hrms:feedback-ready";
        if (cache is not null && cacheSeconds > 0 && cache.TryGetValue(cacheKey, out bool cachedReady))
        {
            return cachedReady;
        }

        var ready = await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.feedback_summaries','U') IS NOT NULL AND ISNULL(COL_LENGTH('dbo.feedback_rounds','row_version'),0)=8 AND ISNULL(COL_LENGTH('dbo.feedback_assignments','row_version'),0)=8 AND ISNULL(COL_LENGTH('dbo.feedback_summaries','row_version'),0)=8 AND (SELECT COUNT(*) FROM sys.triggers WHERE name IN ('TR_feedback_round_guard','TR_feedback_assignment_guard','TR_feedback_summary_immutable','TR_feedback_summary_release_guard') AND is_disabled=0)=4 THEN 1 ELSE 0 END AS Value").SingleAsync(ct) == 1;
        if (cache is not null && cacheSeconds > 0 && ready)
        {
            cache.Set(cacheKey, true, TimeSpan.FromSeconds(Math.Clamp(cacheSeconds, 1, 300)));
        }
        return ready;
    }
    public async Task<AppraisalActor> Hr(string right, CancellationToken ct)
    {
        var actor = await Access("appraisal-360", ct);
        if (!actor.Access.CanViewSensitive || actor.Access.DataScope != "COMPANY") throw new UnauthorizedAccessException();
        AppraisalAuthorization.Operation(actor, right);
        return actor;
    }
    public async Task<List<FeedbackPerson>> People(long company, CancellationToken ct) =>
        await db.Employees.Where(e => e.CompanyId == company && e.IsActive && e.DeletedAt == null &&
            db.Users.Any(u => u.EmployeeId == e.Id && u.IsActive && u.DeletedAt == null && u.LockedAt == null))
            .OrderBy(e => e.FullName).Select(e => new FeedbackPerson(e.Id, e.FullName ?? e.EmployeeNo ?? Loc.T("Employee"), e.SuperiorId)).ToListAsync(ct);
    private static bool ArePeers(FeedbackPerson reviewee, FeedbackPerson reviewer) =>
        reviewee.Id != reviewer.Id && reviewee.SuperiorId.HasValue && reviewee.SuperiorId == reviewer.SuperiorId;

    internal const string ReportingRelationships = "AUTO";

    internal Task<HashSet<long>> Feedback360ReviewerIdsAsync(long company, CancellationToken ct) =>
        authorization.Feedback360ReviewerIdsAsync(company, ct);

    internal static string Relationship(FeedbackPerson reviewee, FeedbackPerson reviewer)
    {
        if (reviewee.SuperiorId == reviewer.Id) return "MANAGER";
        if (reviewer.SuperiorId == reviewee.Id) return "DIRECT_REPORT";
        return ArePeers(reviewee, reviewer) ? "PEER" : "COLLABORATOR";
    }

    private IQueryable<FeedbackRound> Rounds(long company) => db.Set<FeedbackRound>().Where(r => r.CompanyId == company);
    private IQueryable<FeedbackRound> VisibleRounds(AppraisalActor actor) =>
        Rounds(actor.CompanyId).Where(r => !db.Set<FeedbackAssignment>().Any(a => a.RoundId == r.Id && a.EmployeeId == actor.EmployeeId));

    public async Task<List<FeedbackRoundParticipant>> RoundParticipants(long? cycleId, CancellationToken ct)
    {
        var actor = await Hr("view", ct);
        return await (from round in VisibleRounds(actor)
                      where cycleId == null || round.CycleId == cycleId
                      join assignment in db.Set<FeedbackAssignment>() on round.Id equals assignment.RoundId
                      join employee in db.Employees on assignment.EmployeeId equals employee.Id
                      where employee.CompanyId == actor.CompanyId
                      select new FeedbackRoundParticipant(round.Id, employee.Id, employee.FullName ?? employee.EmployeeNo ?? ""))
                     .Distinct().ToListAsync(ct);
    }
    public async Task<List<FeedbackRound>> ListRounds(CancellationToken ct, long? cycleId = null)
    {
        var actor = await Hr("view", ct);
        return await VisibleRounds(actor).AsNoTracking()
            .Where(round => !cycleId.HasValue || round.CycleId == cycleId)
            .OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
    }
    public async Task<Dictionary<long, FeedbackRoundCount>> Counts(CancellationToken ct, long? cycleId = null)
    {
        var actor = await Hr("view", ct);
        return await (from assignment in db.Set<FeedbackAssignment>()
                      join round in Rounds(actor.CompanyId) on assignment.RoundId equals round.Id
                      where !cycleId.HasValue || round.CycleId == cycleId
                      group assignment by round.Id into assignments
                      select new FeedbackRoundCount(assignments.Key, assignments.Count(), assignments.Count(a => a.SubmittedAt != null))).ToDictionaryAsync(c => c.Id, ct);
    }
    public async Task<FeedbackRound> Round(long id, CancellationToken ct)
    {
        var actor = await Hr("view", ct);
        return await VisibleRounds(actor).AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException();
    }
    public async Task<List<FeedbackTask>> Assignments(long roundId, CancellationToken ct)
    {
        var round = await Round(roundId, ct);
        return await Tasks().Where(x => x.Round.Id == round.Id).AsNoTracking().ToListAsync(ct);
    }
    public async Task<FeedbackTask?> SubmittedResponse(long roundId, long assignmentId, CancellationToken ct)
    {
        var round = await Round(roundId, ct);
        return await Tasks().AsNoTracking().SingleOrDefaultAsync(t =>
            t.Round.Id == round.Id && t.Assignment.Id == assignmentId && t.Assignment.SubmittedAt != null, ct);
    }
    private IQueryable<FeedbackTask> Tasks() =>
        from assignment in db.Set<FeedbackAssignment>()
        join round in db.Set<FeedbackRound>() on assignment.RoundId equals round.Id
        join employee in db.Employees on assignment.EmployeeId equals employee.Id
        join reviewer in db.Employees on assignment.ReviewerId equals reviewer.Id
        select new FeedbackTask { Assignment = assignment, Round = round, Employee = employee.FullName ?? Loc.T("Employee"), Reviewer = reviewer.FullName ?? Loc.T("Employee"), CycleName = db.Set<AppraisalCycle>()
            .Where(c => c.Id == round.CycleId && c.CompanyId == round.CompanyId && c.DeletedAt == null)
            .Select(c => c.CycleName).FirstOrDefault() };
    public async Task<List<FeedbackTask>> Inbox(string slug, CancellationToken ct)
    {
        var actor = await Access(slug, ct);
        var tasks = new List<FeedbackTask>();
        foreach (var (module, kind) in new[] { ("assigned-peer-reviews", "PEER"), ("assigned-360-reviews", "360") })
        {
            try { await Access(module, ct); } catch (UnauthorizedAccessException) { continue; }
            tasks.AddRange(await Tasks().Where(x => x.Round.CompanyId == actor.CompanyId && x.Round.Kind == kind &&
                x.Assignment.ReviewerId == actor.EmployeeId && x.Round.State != "DRAFT").AsNoTracking().ToListAsync(ct));
        }
        return tasks.OrderBy(x => x.Assignment.SubmittedAt.HasValue).ThenBy(x => x.Round.DueDate).ThenBy(x => x.Assignment.Id).ToList();
    }
    public async Task<FeedbackTask> Task(long id, CancellationToken ct)
    {
        // Resolve company and actual assignment permission before exposing its content.
        var task = await Tasks().AsNoTracking().SingleOrDefaultAsync(x => x.Assignment.Id == id, ct) ?? throw new KeyNotFoundException();
        var actor = await Access(task.Round.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews", ct);
        if (task.Round.CompanyId != actor.CompanyId || task.Assignment.ReviewerId != actor.EmployeeId || task.Round.State == "DRAFT" || !await db.Employees.AnyAsync(e => e.Id == actor.EmployeeId && e.CompanyId == actor.CompanyId && e.IsActive && e.DeletedAt == null, ct))
            throw new UnauthorizedAccessException();
        return task;
    }
    public static void ValidateAnswers(IReadOnlyList<string> questions, IReadOnlyList<FeedbackAnswer> answers, bool submit)
    {
        if (answers.Count != questions.Count || answers.Any(a => a.Rating is < 1 or > 5 || a.Comment?.Length > 4000) ||
            submit && answers.Any(a => !a.Rating.HasValue))
            throw new AppraisalRuleException(Loc.T("Answer each required question with a rating from 1 to 5. Comments can contain up to 4,000 characters."));
    }
    private static void Version(byte[] current, string expected)
    {
        if (Convert.ToBase64String(current) != expected) throw new AppraisalRuleException(Loc.T("This record changed. Reload before saving."));
    }
    private async Task Atomic(Func<Task> action, CancellationToken ct)
    {
        try { await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await action(); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }); }
        catch (DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); throw new AppraisalRuleException(Loc.T("This record changed. Reload before saving.")); }

    }
    private void Log(AppraisalActor actor, long id, string operation, object? values = null, object? before = null, object? after = null) =>
        audit.Record("FeedbackRound", operation == "Create" ? AuditAction.Create : AuditAction.Update, id, "Feedback: " + operation,
            new { companyId = actor.CompanyId, actorEmployeeId = actor.EmployeeId, operation, values, before, after });
    public async Task<long> Create(string name, long cycle, DateOnly due, string kind, string questions,
        long[] employees, long[] reviewers, string perspective, CancellationToken ct, bool standalone = true)
    {
        long id = 0;
        await Atomic(async () =>
        {
            var actor = await Hr("create", ct);
            var today = await time.GetTodayAsync(ct);
            var questionnaire = questions.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var useReportingRelationships = kind == "360" && perspective == ReportingRelationships;
            if (string.IsNullOrWhiteSpace(name) || name.Length > 200 || JsonSerializer.Serialize(questionnaire).Length > 60000 || questionnaire.Length is < 1 or > 30 ||
                questionnaire.Any(q => q.Length > 300) || due < today || kind is not ("PEER" or "360") ||
                (!useReportingRelationships && !Perspectives.Contains(perspective)) || kind == "PEER" && perspective != "PEER")
                throw new AppraisalRuleException(Loc.T("Enter a name, future deadline, review type and 1–30 questions (up to 300 characters each)."));
            if (!await db.Set<AppraisalCycle>().AnyAsync(c => c.Id == cycle && c.CompanyId == actor.CompanyId &&
                c.DeletedAt == null && c.IsActive && c.WorkflowVersion == 2 && c.WorkflowState != "CLOSED", ct))
                throw new AppraisalRuleException(Loc.T("Choose an active appraisal cycle."));
            var eligible = (await People(actor.CompanyId, ct)).ToDictionary(person => person.Id);
            if (reviewers.Distinct().Count() != reviewers.Length)
                throw new AppraisalRuleException(Loc.T("Duplicate reviewers are not allowed."));
            employees = employees.Distinct().ToArray();
            if (employees.Contains(actor.EmployeeId ?? 0)) throw new AppraisalRuleException(Loc.T("Ask a different HR administrator to manage a round about you."));
            if (employees.Length == 0 || reviewers.Length == 0 || employees.Concat(reviewers).Any(id => !eligible.ContainsKey(id)))
                throw new AppraisalRuleException(Loc.T("Choose active company employees and reviewers, up to 500 assignments."));
            if (useReportingRelationships)
            {
                var allowedReviewers = await Feedback360ReviewerIdsAsync(actor.CompanyId, ct);
                if (reviewers.Any(reviewer => !allowedReviewers.Contains(reviewer)))
                    throw new AppraisalRuleException(Loc.T("Choose reviewers with 360° feedback access."));
            }
            if (kind == "PEER" && reviewers.Any(reviewer =>
                !employees.Any(employee => ArePeers(eligible[employee], eligible[reviewer]))))
                throw new AppraisalRuleException(Loc.T("Peer reviewers must share the reviewee’s direct manager."));

            var reviewersByEmployee = employees.ToDictionary(employee => employee, employee => reviewers
                .Where(reviewer => reviewer != employee &&
                    (kind != "PEER" || ArePeers(eligible[employee], eligible[reviewer])))
                .ToArray());
            if (reviewersByEmployee.Values.Sum(matches => matches.Length) > 500)
                throw new AppraisalRuleException(Loc.T("Choose active company employees and reviewers, up to 500 assignments."));
            if (kind == "360" && reviewersByEmployee.Values.Any(matches => matches.Length < 3))
                throw new AppraisalRuleException(Loc.T("Select at least 3 different reviewers for each employee in a 360° round. Self-reviews do not count."));
            if (reviewersByEmployee.Values.Any(matches => matches.Length == 0))
                throw new AppraisalRuleException(Loc.T("Each reviewee needs a different reviewer."));
            if (!standalone && await db.Employees.AnyAsync(e => employees.Contains(e.Id) &&
                !db.Set<Appraisal>().Any(a => a.EmployeeId == e.Id && a.AppraisalCycleId == cycle && a.WorkflowState != "CANCELLED" && a.DeletedAt == null), ct))
                throw new AppraisalRuleException(Loc.T("Choose current appraisal participants, or select standalone developmental feedback."));
            var round = new FeedbackRound { CompanyId = actor.CompanyId, CycleId = cycle, Name = name.Trim(),
                DueDate = due, Kind = kind, QuestionsJson = JsonSerializer.Serialize(questionnaire), CreatedBy = actor.UserId };
            db.Add(round); await db.SaveChangesAsync(ct); id = round.Id;
            foreach (var (employee, matchedReviewers) in reviewersByEmployee)
                foreach (var reviewer in matchedReviewers)
                    db.Add(new FeedbackAssignment { RoundId = id, EmployeeId = employee, ReviewerId = reviewer,
                        Perspective = useReportingRelationships ? Relationship(eligible[employee], eligible[reviewer]) : perspective });
            Log(actor, id, "Create", new { name, cycle, due, kind, employees, reviewers, perspective });
        }, ct);
        return id;
    }
    public async Task Save(long id, string version, List<FeedbackAnswer> answers, bool submit, CancellationToken ct)
    {
        await Atomic(async () =>
        {
            var task = await Task(id, ct);
            var actor = await Access(task.Round.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews", ct);
            AppraisalAuthorization.Operation(actor, "edit");
            Version(task.Assignment.RowVersion, version);
            if (task.Round.State != "OPEN" || task.Assignment.SubmittedAt.HasValue)
                throw new AppraisalRuleException(Loc.T("This review is locked."));
            ValidateAnswers(Read<string[]>(task.Round.QuestionsJson), answers, submit);
            var assignment = await db.Set<FeedbackAssignment>().SingleAsync(a => a.Id == id, ct);
            assignment.AnswersJson = JsonSerializer.Serialize(answers); assignment.SavedAt = DateTimeOffset.UtcNow;
            if (submit)
            {
                assignment.SubmittedAt = assignment.SavedAt;
                assignment.SubmittedBy = actor.UserId;
                db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = FeedbackNotificationPolicy.ReadyType,
                    EntityId = id, State = "READY", CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow });
            }
            Log(actor, task.Round.Id, submit ? "Submit response" : "Save draft", new { assignmentId = id, answered = answers.Count(a => a.Rating.HasValue) });
        }, ct);
    }
    public async Task<int> Remind(long roundId, long[] assignmentIds, bool allPending, CancellationToken ct)
    {
        var queued = 0;
        await Atomic(async () =>
        {
            var actor = await Hr("edit", ct);
            var round = await Round(roundId, ct);
            if (round.State != "OPEN") throw new AppraisalRuleException(Loc.T("Only open rounds can send reminders."));

            var pending = await db.Set<FeedbackAssignment>()
                .Where(a => a.RoundId == roundId && a.SubmittedAt == null).Select(a => a.Id).ToListAsync(ct);
            var targets = allPending ? pending : assignmentIds.Distinct().ToList();
            if (targets.Count == 0 || targets.Count > 500 || targets.Except(pending).Any())
                throw new AppraisalRuleException(Loc.T("Select pending assignments from this round and try again."));

            var now = DateTimeOffset.UtcNow;
            var cutoff = now.AddHours(-24);
            var recentlyQueued = await db.NotificationEvents
                .Where(e => e.EntityType == nameof(FeedbackAssignment) && e.State == "REMINDER" &&
                    e.CreatedAt > cutoff && targets.Contains(e.EntityId))
                .Select(e => e.EntityId).ToListAsync(ct);
            var eligible = targets.Except(recentlyQueued).ToArray();
            if (eligible.Length == 0)
                throw new AppraisalRuleException(Loc.T("These assignments already received a reminder request in the last 24 hours."));

            var operationId = Guid.NewGuid();
            db.NotificationEvents.AddRange(eligible.Select(id => new NotificationEvent
            {
                OperationId = operationId, EntityType = nameof(FeedbackAssignment), EntityId = id,
                State = "REMINDER", CreatedAt = now, NextAttemptAt = now
            }));
            queued = eligible.Length;
            Log(actor, roundId, "Remind reviewers", new { assignmentIds = eligible });
        }, ct);
        return queued;
    }

    public async Task Manage(long id, string version, string operation, string reason, long employee,
        long reviewer, string perspective, DateOnly due, string strengths, string development, CancellationToken ct, long previousReviewer = 0)
    {
        await Atomic(async () =>
        {
            var actor = await Hr(operation is "open" or "release" ? "approve" : "edit", ct);
            var round = await db.Set<FeedbackRound>().SingleOrDefaultAsync(r => r.Id == id && r.CompanyId == actor.CompanyId, ct) ?? throw new KeyNotFoundException();
            if (await db.Set<FeedbackAssignment>().AnyAsync(a => a.RoundId == id && a.EmployeeId == actor.EmployeeId, ct)) throw new UnauthorizedAccessException();
            Version(round.RowVersion, version);
            var assignments = await db.Set<FeedbackAssignment>().Where(a => a.RoundId == id).ToListAsync(ct);
            if (round.State is "RELEASED" or "CANCELLED") throw new AppraisalRuleException(Loc.T("Released rounds are locked."));
            var before = new { round.State, round.DueDate };
            if (operation == "open")
            {
                var eligible = (await People(actor.CompanyId, ct)).Select(p => p.Id).ToHashSet();
                if (round.State != "DRAFT" || assignments.Count == 0 || assignments.Any(a => !eligible.Contains(a.EmployeeId) || !eligible.Contains(a.ReviewerId))) throw new AppraisalRuleException(Loc.T("Only a draft with assignments can open."));
                if (round.Kind == "360" && assignments.GroupBy(a => a.EmployeeId).Any(group =>
                    group.Where(a => a.ReviewerId != group.Key).Select(a => a.ReviewerId).Distinct().Count() < 3))
                    throw new AppraisalRuleException(Loc.T("Select at least 3 different reviewers for each employee in a 360° round. Self-reviews do not count."));
                round.State = "OPEN";
                foreach (var assignment in assignments)
                    db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(FeedbackAssignment), EntityId = assignment.Id, State = "OPEN", CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow });
            }
            else if (operation is "assign" or "reassign")
            {
                if (round.State != "DRAFT") throw new AppraisalRuleException(Loc.T("Reviewer assignments lock when the round opens."));
                var current = operation == "reassign"
                    ? assignments.SingleOrDefault(a => a.EmployeeId == employee && a.ReviewerId == previousReviewer && a.SubmittedAt == null)
                        ?? throw new AppraisalRuleException(Loc.T("Assignment not found."))
                    : null;
                if (current == null && assignments.Count >= 500)
                    throw new AppraisalRuleException(Loc.T("A round can contain up to 500 assignments."));
                perspective = current?.Perspective ?? perspective;
                var eligible = (await People(actor.CompanyId, ct)).ToDictionary(person => person.Id);
                if (employee == actor.EmployeeId) throw new AppraisalRuleException(Loc.T("Ask independent HR to manage feedback about you."));
                if (!eligible.ContainsKey(employee) || !eligible.ContainsKey(reviewer) || employee == reviewer || !Perspectives.Contains(perspective) ||
                    round.Kind == "PEER" && perspective != "PEER" || assignments.Any(a => a.EmployeeId == employee && a.ReviewerId == reviewer))
                    throw new AppraisalRuleException(Loc.T("Choose different, eligible people and a valid perspective. Duplicate reviewers are not allowed."));
                if (round.Kind == "PEER" && !ArePeers(eligible[employee], eligible[reviewer]))
                    throw new AppraisalRuleException(Loc.T("Peer reviewers must share the reviewee’s direct manager."));
                if (current == null)
                    db.Add(new FeedbackAssignment { RoundId = id, EmployeeId = employee, ReviewerId = reviewer, Perspective = perspective });
                else
                    current.ReviewerId = reviewer;
            }
            else if (operation == "basics")
            {
                if (round.State != "DRAFT") throw new AppraisalRuleException(Loc.T("Questions lock when the round opens."));
                var questions = development.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (string.IsNullOrWhiteSpace(strengths) || strengths.Length > 200 || questions.Length is < 1 or > 30 || questions.Any(q => q.Length > 300))
                    throw new AppraisalRuleException(Loc.T("Enter a round name and 1–30 questions, up to 300 characters each."));
                round.Name = strengths.Trim(); round.QuestionsJson = JsonSerializer.Serialize(questions);
            }
            else if (operation == "remove")
            {
                if (round.State != "DRAFT") throw new AppraisalRuleException(Loc.T("Assignments lock when the round opens."));
                var assignment = assignments.SingleOrDefault(a => a.EmployeeId == employee && a.ReviewerId == reviewer) ?? throw new AppraisalRuleException(Loc.T("Assignment not found."));
                db.Remove(assignment);
            }
            else if (operation == "cancel")
            {
                if (string.IsNullOrWhiteSpace(reason) || reason.Length > 1000) throw new AppraisalRuleException(Loc.T("Enter a cancellation reason (up to 1,000 characters)."));
                if (await db.Set<FeedbackSummary>().AnyAsync(s => s.RoundId == id, ct)) throw new AppraisalRuleException(Loc.T("A round with released summaries cannot be cancelled."));
                round.State = "CANCELLED";
            }
            else if (operation == "deadline")
            {
                if (due < await time.GetTodayAsync(ct) || string.IsNullOrWhiteSpace(reason) || reason.Length > 1000) throw new AppraisalRuleException(Loc.T("Enter a future deadline and a change reason."));
                round.DueDate = due;
                // Existing in-app tasks follow the new deadline without re-emailing reviewers.
                var zone = await time.GetTimeZoneAsync(ct);
                var dueAt = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(due.ToDateTime(new TimeOnly(23,59,59), DateTimeKind.Unspecified), zone));
                var ids = assignments.Select(a => a.Id).ToArray();
                var notifications = await db.NotificationRecipients.Where(n => n.EntityType == nameof(FeedbackAssignment) && ids.Contains(n.EntityId) && n.CompanyId == actor.CompanyId).ToListAsync(ct);
                foreach (var notification in notifications) notification.DueAt = dueAt;
            }
            else if (operation == "release")
            {
                if (round.State != "OPEN" || !actor.EmployeeId.HasValue || assignments.Any(a => a.EmployeeId == actor.EmployeeId || a.ReviewerId == actor.EmployeeId))
                    throw new AppraisalRuleException(Loc.T("Release requires independent HR who is neither a reviewee nor a reviewer in this round."));
                var responses = assignments.Where(a => a.EmployeeId == employee).ToList();
                if (responses.Count == 0 || responses.Any(a => !a.SubmittedAt.HasValue)) throw new AppraisalRuleException(Loc.T("Wait for all assigned responses for this employee."));
                if (!await db.Employees.AnyAsync(e => e.Id == actor.EmployeeId && e.CompanyId == actor.CompanyId && e.IsActive && e.DeletedAt == null, ct)) throw new UnauthorizedAccessException();
                var ratings = Aggregate(responses);
                if (ratings.Count == 0) throw new AppraisalRuleException(Loc.T("At least one perspective needs three submitted responses."));
                if (string.IsNullOrWhiteSpace(strengths) || string.IsNullOrWhiteSpace(development) || strengths.Length > 4000 || development.Length > 4000)
                    throw new AppraisalRuleException(Loc.T("Write strengths and development areas, up to 4,000 characters each. Exclude names and quotations."));
                if (await db.Set<FeedbackSummary>().AnyAsync(s => s.RoundId == id && s.EmployeeId == employee, ct))
                    throw new AppraisalRuleException(Loc.T("This summary has already been released."));
                var summary = new FeedbackSummary { RoundId = id, EmployeeId = employee, RatingsJson = JsonSerializer.Serialize(ratings),
                    Strengths = strengths.Trim(), Development = development.Trim(), ReleasedAt = DateTimeOffset.UtcNow, ReleasedBy = actor.UserId };
                db.Add(summary);
                await db.SaveChangesAsync(ct);
                db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(FeedbackSummary),
                    EntityId = summary.Id, State = "RELEASED", CreatedAt = summary.ReleasedAt ?? DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow });
                if (await db.Set<FeedbackSummary>().CountAsync(s => s.RoundId == id, ct) == assignments.Select(a => a.EmployeeId).Distinct().Count()) round.State = "RELEASED";
            }
            else throw new AppraisalRuleException(Loc.T("Unknown feedback action."));
            // Update the round for concurrency checks even when its assignments change.
            db.Entry(round).Property(r => r.State).IsModified = true;
            Log(actor, id, operation, new { reason, employee, reviewer, previousReviewer, perspective, due },
                before, new { round.State, round.DueDate });
        }, ct);
    }
    public static List<FeedbackRating> Aggregate(IEnumerable<FeedbackAssignment> assignments) =>
        assignments.Where(a => a.SubmittedAt.HasValue).GroupBy(a => a.Perspective)
            .Where(g => g.Count() >= 3).Select(g => new FeedbackRating(g.Key,
                decimal.Round(g.SelectMany(a => Read<List<FeedbackAnswer>>(a.AnswersJson)).Where(a => a.Rating.HasValue).Average(a => (decimal)a.Rating!.Value), 2))).ToList();
    public async Task<List<EmployeeFeedback>> Released(long? cycle, long employee, CancellationToken ct)
    {
        var actor = await Access("my-appraisal", ct);
        if (actor.EmployeeId != employee) return [];
        return await (from summary in db.Set<FeedbackSummary>().AsNoTracking()
                      join round in Rounds(actor.CompanyId) on summary.RoundId equals round.Id
                      where (!cycle.HasValue || round.CycleId == cycle.Value) && summary.EmployeeId == employee && summary.ReleasedAt != null
                          && db.Set<AppraisalCycle>().Any(c => c.Id == round.CycleId && c.CompanyId == actor.CompanyId)
                      orderby summary.ReleasedAt descending, summary.Id descending
                      select new EmployeeFeedback(round.Name, round.Kind, summary.RatingsJson, summary.Strengths, summary.Development) {
                          CycleId = round.CycleId,
                          ReleasedAt = summary.ReleasedAt,
                          CycleName = db.Set<AppraisalCycle>().Where(c => c.Id == round.CycleId).Select(c => c.CycleName).First(),
                          Standalone = !db.Set<Appraisal>().Any(a => a.EmployeeId == employee && a.AppraisalCycleId == round.CycleId && a.DeletedAt == null && a.WorkflowState != "CANCELLED")
                      }).ToListAsync(ct);
    }
    public async Task<Dictionary<long,long[]>> ParticipantCycles(CancellationToken ct)
    {
        var actor=await Hr("view",ct);
        var rows=await (from a in db.Set<Appraisal>().AsNoTracking() join c in db.Set<AppraisalCycle>() on a.AppraisalCycleId equals c.Id
            where c.CompanyId==actor.CompanyId && c.DeletedAt==null && a.DeletedAt==null && a.WorkflowState!="CANCELLED"
            select new {a.EmployeeId,a.AppraisalCycleId}).Distinct().ToListAsync(ct);
        return rows.GroupBy(a=>a.EmployeeId).ToDictionary(g=>g.Key,g=>g.Select(a=>a.AppraisalCycleId).ToArray());
    }
    public async Task<HashSet<long>> CycleParticipants(long cycle, CancellationToken ct)
    {
        var actor = await Hr("view", ct);
        return (await db.Set<Appraisal>().Where(a => a.AppraisalCycleId == cycle && a.DeletedAt == null && a.WorkflowState != "CANCELLED" &&
            db.Set<AppraisalCycle>().Any(c => c.Id == a.AppraisalCycleId && c.CompanyId == actor.CompanyId)).Select(a => a.EmployeeId).ToListAsync(ct)).ToHashSet();
    }
    internal async Task<(IReadOnlyDictionary<long, CycleFeedbackTotals> Totals, bool CanCreate)> CycleProgressTotalsAsync(long[] cycleIds, CancellationToken ct)
    {
        var actor = await Hr("view", ct);
        var rounds = await VisibleRounds(actor)
            .Where(round => cycleIds.Contains(round.CycleId) && round.Kind == "360" && round.State != "CANCELLED")
            .Select(round => new
            {
                round.CycleId,
                Assigned = db.Set<FeedbackAssignment>().Count(assignment => assignment.RoundId == round.Id),
                Submitted = db.Set<FeedbackAssignment>().Count(assignment => assignment.RoundId == round.Id && assignment.SubmittedAt != null),
                Released = db.Set<FeedbackSummary>().Count(summary => summary.RoundId == round.Id && summary.ReleasedAt != null)
            }).ToListAsync(ct);
        return (rounds.GroupBy(round => round.CycleId).ToDictionary(group => group.Key,
            group => new CycleFeedbackTotals(group.Count(), group.Sum(round => round.Assigned),
                group.Sum(round => round.Submitted), group.Sum(round => round.Released))), actor.Access.CanCreate);
    }

    public async Task<List<CycleFeedbackProgress>> CycleProgress(long cycle, CancellationToken ct)
    {
        var actor = await Hr("view", ct);
        var rounds = await Rounds(actor.CompanyId).Where(r => r.CycleId == cycle &&
            !db.Set<FeedbackAssignment>().Any(a => a.RoundId == r.Id && a.EmployeeId == actor.EmployeeId)).AsNoTracking().OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
        var ids = rounds.Select(r => r.Id).ToArray();
        var assignments = await db.Set<FeedbackAssignment>().Where(a => ids.Contains(a.RoundId)).AsNoTracking()
            .Select(a => new { a.RoundId, a.EmployeeId, a.SubmittedAt }).ToListAsync(ct);
        var summaries = await db.Set<FeedbackSummary>().Where(s => ids.Contains(s.RoundId) && s.ReleasedAt != null)
            .Select(s => new { s.RoundId, s.EmployeeId }).ToListAsync(ct);
        return rounds.SelectMany(r => assignments.Where(a => a.RoundId == r.Id).GroupBy(a => a.EmployeeId)
            .Select(g => new CycleFeedbackProgress(r.Id, r.Name, r.State, r.DueDate, g.Key, g.Count(), g.Count(a => a.SubmittedAt != null), summaries.Any(s => s.RoundId == r.Id && s.EmployeeId == g.Key)))).ToList();
    }
    public async Task<List<EmployeeFeedback>> ReviewerSummaries(string slug, long appraisal, CancellationToken ct)
    {
        if (slug is not ("team-appraisals" or "review-subordinates" or "staff-scorecard")) throw new UnauthorizedAccessException();
        var actor = await Access(slug, ct);
        if (!actor.Access.CanViewSensitive || actor.EmployeeId == null) throw new UnauthorizedAccessException();
        var review = await db.Set<Appraisal>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == appraisal && a.DeletedAt == null &&
            db.Set<AppraisalCycle>().Any(c => c.Id == a.AppraisalCycleId && c.CompanyId == actor.CompanyId), ct) ?? throw new KeyNotFoundException();
        if (review.EmployeeId == actor.EmployeeId || (slug == "staff-scorecard" ? review.AssignedHrEmployeeId != actor.EmployeeId : review.SupervisorId != actor.EmployeeId))
            throw new UnauthorizedAccessException();
        return await (from s in db.Set<FeedbackSummary>().AsNoTracking() join r in Rounds(actor.CompanyId) on s.RoundId equals r.Id
            where r.CycleId == review.AppraisalCycleId && s.EmployeeId == review.EmployeeId && s.ReleasedAt != null
            orderby s.ReleasedAt descending
            select new EmployeeFeedback(r.Name,r.Kind,s.RatingsJson,s.Strengths,s.Development) { CycleId=r.CycleId,
                CycleName=db.Set<AppraisalCycle>().Where(c => c.Id == r.CycleId).Select(c => c.CycleName).First() }).ToListAsync(ct);
    }

}
