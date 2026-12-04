using HrmsLogin.Services.Localization;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record TaskPerson(long Id, string Name, long? SuperiorId);
public sealed record AppraisalMilestone(long AppraisalId, long CycleId, long EmployeeId, string Title,
    DateOnly Due, DateTimeOffset? CompletedAt, string Section);
public sealed record TaskFileInput(string Name, byte[] Data);
public sealed class TaskCalendarInput
{
    public Guid RequestId { get; set; }
    public string Operation { get; set; } = "";
    public long Id { get; set; }
    public string Version { get; set; } = "";
    public string? Title { get; set; }
    public string? Description { get; set; }
    public string Priority { get; set; } = "NORMAL";
    public DateOnly StartDate { get; set; }
    public DateOnly DueDate { get; set; }
    public long? CycleId { get; set; }
    public long? GoalId { get; set; }
    public List<long> Assignees { get; set; } = [];
    public int Weight { get; set; } = 1;
    public int Repeat { get; set; } = 1;
    public int EveryDays { get; set; } = 7;
    public int? Quality { get; set; }
    public string? Note { get; set; }
    public List<IFormFile> Files { get; set; } = [];
}

public sealed class AppraisalTaskService(HrmsDbContext db, ICompanyTimeService time, IHrmsAuditWriter audit)
{
    public const string PersonalSlug = "my-tasks";
    public const string TeamSlug = "team-tasks";
    public static bool IsCalendar(string slug) => slug is PersonalSlug or TeamSlug;
    public static async Task<bool> ReadyAsync(HrmsDbContext db, CancellationToken ct) => db.Database.IsSqlServer()
        ? await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.appraisal_task_policies','U') IS NULL THEN 0 ELSE 1 END AS Value").SingleAsync(ct) == 1
        : true;

    public static async Task<List<TaskPerson>> PeopleAsync(HrmsDbContext db, long company, CancellationToken ct) =>
        await db.Employees.AsNoTracking().Where(x => x.CompanyId == company && x.IsActive && x.DeletedAt == null)
            .OrderBy(x => x.FullName).ThenBy(x => x.Id).Select(x => new TaskPerson(x.Id, x.FullName ?? x.EmployeeNo ?? "", x.SuperiorId)).ToListAsync(ct);

    public async Task<HashSet<long>> EmployeesWithActiveLoginsAsync(long companyId, IEnumerable<long> employeeIds, CancellationToken ct)
    {
        var ids = employeeIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        var linked = await (from user in db.Users
                            join employee in db.Employees on user.EmployeeId equals employee.Id
                            where ids.Contains(employee.Id) && employee.CompanyId == companyId
                                && employee.IsActive && employee.DeletedAt == null
                                && user.IsActive && user.DeletedAt == null && user.LockedAt == null
                            select employee.Id).Distinct().ToListAsync(ct);
        return linked.ToHashSet();
    }

    public static HashSet<long> Reports(IEnumerable<TaskPerson> people, long supervisor)
    {
        var children = people.ToLookup(x => x.SuperiorId);
        var found = new HashSet<long> { supervisor };
        var pending = new Queue<long>();
        pending.Enqueue(supervisor);
        while (pending.TryDequeue(out var parent))
            foreach (var child in children[parent])
                if (found.Add(child.Id)) pending.Enqueue(child.Id);
        found.Remove(supervisor);
        return found;
    }

    public async Task<HashSet<long>> ScopeAsync(AppraisalActor actor, CancellationToken ct)
    {
        if (actor.EmployeeId is not long employee) throw new UnauthorizedAccessException();
        var people = await PeopleAsync(db, actor.CompanyId, ct);
        if (!people.Any(x => x.Id == employee)) throw new UnauthorizedAccessException();
        return actor.Access.RouteSlug == TeamSlug ? Reports(people, employee) : [employee];
    }

    public IQueryable<AppraisalTask> Visible(AppraisalActor actor, HashSet<long> scope)
    {
        var team = actor.Access.RouteSlug == TeamSlug;
        return db.Set<AppraisalTask>().Where(x => x.CompanyId == actor.CompanyId && scope.Contains(x.EmployeeId)
            && (!team || x.AssignerId != null));
    }

    public static bool IsOpen(string status) => status is "TODO" or "IN_PROGRESS" or "RETURNED";

    public static async Task<List<AppraisalMilestone>> MilestonesAsync(HrmsDbContext db, long company,
        long[] employees, CancellationToken ct, long? cycleId = null)
    {
        var rows = await (from a in db.Set<Appraisal>().AsNoTracking()
                          join c in db.Set<AppraisalCycle>().AsNoTracking() on a.AppraisalCycleId equals c.Id
                          where c.CompanyId == company && c.DeletedAt == null && c.WorkflowVersion == 2
                              && (c.WorkflowState == "OPEN" || c.WorkflowState == "CLOSED")
                              && (cycleId == null || c.Id == cycleId) && a.DeletedAt == null && a.WorkflowState != "CANCELLED"
                              && a.WorkflowVersion == 2 && (employees.Contains(a.EmployeeId) || employees.Contains(a.SupervisorId)
                                  || a.AssignedHrEmployeeId != null && employees.Contains(a.AssignedHrEmployeeId.Value))
                          select new { Appraisal = a, Cycle = c }).ToListAsync(ct);
        var ids = rows.Select(x => x.Appraisal.Id).ToArray();
        var agreements = await db.Set<AppraisalGoalAgreement>().AsNoTracking()
            .Where(x => ids.Contains(x.AppraisalId) && x.DeletedAt == null && x.SubmittedAt != null)
            .Select(x => new { x.AppraisalId, x.Revision, x.SubmittedAt }).ToListAsync(ct);
        var result = new List<AppraisalMilestone>();
        foreach (var row in rows)
        {
            var a = row.Appraisal;
            var c = row.Cycle;
            if (employees.Contains(a.EmployeeId))
            {
                var goals = agreements.FirstOrDefault(x => x.AppraisalId == a.Id && x.Revision == a.ReviewRevision)?.SubmittedAt;
                if (c.GoalsDue is { } goalsDue) result.Add(new(a.Id, c.Id, a.EmployeeId, "Goal setting", goalsDue, goals, "my-scorecard"));
                if (c.SelfDue is { } selfDue) result.Add(new(a.Id, c.Id, a.EmployeeId, "Self assessment", selfDue, a.SelfSubmittedAt, "self-assessment"));
            }
            if (employees.Contains(a.SupervisorId) && a.SupervisorId != a.EmployeeId && c.ManagerDue is { } managerDue)
                result.Add(new(a.Id, c.Id, a.SupervisorId, "Manager review", managerDue, a.SupervisorSubmittedAt, "team-appraisals"));
            if (a.AssignedHrEmployeeId is long hr && hr != a.EmployeeId && employees.Contains(hr) && c.FinalizationDue is { } finalDue)
                result.Add(new(a.Id, c.Id, hr, "HR finalization", finalDue, a.HrReviewedAt ?? a.ReleasedAt, "staff-scorecard"));
        }
        return result;
    }

    public static async Task<TaskScoreBreakdown> ScoreAsync(HrmsDbContext db, long company, long cycleId,
        long employee, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var policy = await db.Set<AppraisalTaskPolicy>().AsNoTracking().SingleOrDefaultAsync(x => x.CycleId == cycleId, ct) ?? new();
        var tasks = await db.Set<AppraisalTask>().AsNoTracking()
            .Where(x => x.CompanyId == company && x.CycleId == cycleId && x.EmployeeId == employee && x.AssignerId != null
                && x.Status != "CANCELLED" && (x.OriginalDue <= today || x.FirstSubmittedAt != null))
            .Select(x => new TaskScoreItem(x.Weight, x.Status == "APPROVED", x.SubmittedOnTime, x.Quality)).ToListAsync(ct);
        var milestones = await MilestonesAsync(db, company, [employee], ct, cycleId);
        tasks.AddRange(milestones.Where(x => x.Due <= today || x.CompletedAt.HasValue).Select(x =>
            new TaskScoreItem(1, x.CompletedAt.HasValue, x.CompletedAt is { } instant
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime) <= x.Due : null, null)));
        return AppraisalTaskScoring.Calculate(tasks, policy);
    }

    public async Task<long> SaveAsync(AppraisalActor actor, TaskCalendarInput input, IReadOnlyList<TaskFileInput> files, CancellationToken ct)
    {
        var team = actor.Access.RouteSlug == TeamSlug;
        var operation = input.Operation;
        AppraisalAuthorization.Operation(actor, operation == "create" ? "create" : operation is "approve" or "return" or "reopen" ? "approve" : "edit");
        var scope = await ScopeAsync(actor, ct);
        var employee = actor.EmployeeId!.Value;
        var now = await time.GetNowAsync(ct);
        var today = DateOnly.FromDateTime(now.DateTime);
        if (operation == "create") return await CreateAsync(actor, input, files, scope, team, ct);
        var task = await Visible(actor, scope).SingleOrDefaultAsync(x => x.Id == input.Id, ct) ?? throw new UnauthorizedAccessException();
        if (Convert.ToBase64String(task.Version) != input.Version) throw new AppraisalRuleException(Loc.T("This task changed. Reload it before continuing."));
        if (task.CycleId is long cycle && operation != "comment"
            && !await db.Set<AppraisalCycle>().AnyAsync(x => x.Id == cycle && x.CompanyId == actor.CompanyId && x.DeletedAt == null && x.WorkflowState == "OPEN", ct))
            throw new AppraisalRuleException(Loc.T("This appraisal cycle is closed."));
        if (files.Count > 0 && (team || operation != "submit" || task.AssignerId == null))
            throw new AppraisalRuleException(Loc.T("Files are accepted only with an assignment or a work submission."));
        var original = new { task.Status, task.Quality, task.DueDate };
        var note = input.Note?.Trim();
        if (note?.Length > 4000) throw new AppraisalRuleException(Loc.T("Enter a note of up to 4,000 characters."));
        switch (operation)
        {
            case "start" when !team && task.AssignerId != null && task.Status == "TODO":
                task.Status = "IN_PROGRESS";
                break;
            case "complete" when !team && task.AssignerId == null && IsOpen(task.Status):
                task.Status = "APPROVED";
                break;
            case "reschedule" when !team && task.AssignerId == null && IsOpen(task.Status):
                ValidateDates(input.DueDate, input.DueDate);
                task.StartDate = task.OriginalDue = task.DueDate = input.DueDate;
                break;
            case "submit" when !team && task.AssignerId != null && IsOpen(task.Status):
                if (files.Count == 0 && string.IsNullOrWhiteSpace(note)) throw new AppraisalRuleException(Loc.T("Add work files or a submission note."));
                task.Status = "SUBMITTED";
                if (task.FirstSubmittedAt == null)
                {
                    task.FirstSubmittedAt = now.ToUniversalTime();
                    task.SubmittedOnTime = today <= task.OriginalDue;
                }
                task.Files.AddRange(files.Select(x => new AppraisalTaskFile { Name = x.Name, Data = x.Data, Submission = true }));
                break;
            case "approve" when team && task.Status == "SUBMITTED":
                if (input.Quality is not (>= 1 and <= 5)) throw new AppraisalRuleException(Loc.T("Select a quality rating from 1 to 5."));
                task.Status = "APPROVED";
                task.Quality = input.Quality;
                break;
            case "return" when team && task.Status == "SUBMITTED" && !string.IsNullOrWhiteSpace(note):
                task.Status = "RETURNED";
                break;
            case "reopen" when team && task.Status == "APPROVED" && !string.IsNullOrWhiteSpace(note):
                task.Status = "RETURNED";
                task.Quality = null;
                break;
            case "extend" when team && IsOpen(task.Status) && input.DueDate > task.DueDate && !string.IsNullOrWhiteSpace(note):
                ValidateDates(task.StartDate, input.DueDate);
                task.DueDate = input.DueDate;
                task.DueSoonSent = task.OverdueSent = false;
                break;
            case "cancel" when IsOpen(task.Status) && (team || task.AssignerId == null) && !string.IsNullOrWhiteSpace(note):
                task.Status = "CANCELLED";
                break;
            case "comment" when task.Status != "CANCELLED" && !string.IsNullOrWhiteSpace(note):
                break;
            default:
                throw new AppraisalRuleException(Loc.T("This action is unavailable in the current status or requires a reason."));
        }
        task.ChangedAt = now.ToUniversalTime();
        if (!string.IsNullOrWhiteSpace(note))
            task.Comments.Add(new() { AuthorId = employee, CreatedAt = now.ToUniversalTime(), Text = note });
        audit.Record(nameof(AppraisalTask), AuditAction.Update, task.Id, "Task calendar: " + operation,
            new { companyId = actor.CompanyId, before = original, after = new { task.Status, task.Quality, task.DueDate }, reason = operation is "extend" or "reopen" or "cancel" ? note : null });
        if (operation is "submit" or "approve" or "return" or "reopen") Queue(db, task, operation, now);
        await db.SaveChangesAsync(ct);
        return task.Id;
    }

    private async Task<long> CreateAsync(AppraisalActor actor, TaskCalendarInput input, IReadOnlyList<TaskFileInput> files,
        HashSet<long> scope, bool team, CancellationToken ct)
    {
        if (input.RequestId == Guid.Empty) throw new AppraisalRuleException(Loc.T("Reload the assignment form and try again."));
        var existing = await Visible(actor, scope).Where(x => x.CreatedBy == actor.UserId && x.RequestId == input.RequestId
            && (team ? x.AssignerId != null : x.AssignerId == null)).OrderBy(x => x.Id)
            .Select(x => (long?)x.Id).FirstOrDefaultAsync(ct);
        if (existing.HasValue) return existing.Value;
        ValidateDates(input.StartDate, input.DueDate);
        var title = input.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > 200 || input.Description?.Length > 8000
            || input.Priority is not ("LOW" or "NORMAL" or "HIGH"))
            throw new AppraisalRuleException(Loc.T("Enter a valid title, description and priority."));
        var assignees = team ? input.Assignees.Distinct().ToArray() : scope.ToArray();
        if (assignees.Any(x => !scope.Contains(x))) throw new UnauthorizedAccessException();
        if (assignees.Length == 0 || assignees.Length > 50 || input.Repeat is < 1 or > 12
            || input.EveryDays is < 1 or > 31 || input.Weight is < 1 or > 100 || assignees.Length * input.Repeat > 60
            || (long)assignees.Length * input.Repeat * files.Sum(x => (long)x.Data.Length) > 80_000_000)
            throw new AppraisalRuleException(Loc.T("Reduce the number of assignees, occurrences or attachments."));
        if (!team && (input.CycleId != null || input.GoalId != null || input.Repeat != 1 || files.Count > 0))
            throw new AppraisalRuleException(Loc.T("Personal tasks cannot be scored or carry supervisor materials."));
        if (team)
        {
            var eligible = await EmployeesWithActiveLoginsAsync(actor.CompanyId, assignees, ct);
            if (assignees.Any(id => !eligible.Contains(id)))
                throw new AppraisalRuleException(Loc.T("Each assignee needs an active linked HRMS login to see this task."));
            var cycle = await db.Set<AppraisalCycle>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.CycleId
                && x.CompanyId == actor.CompanyId && x.WorkflowVersion == 2 && x.WorkflowState == "OPEN"
                && x.DeletedAt == null, ct) ?? throw new AppraisalRuleException(Loc.T("Select an open appraisal cycle."));
            if (input.GoalId is long goal && !await db.Set<AppraisalGoal>().AnyAsync(x => x.Id == goal
                && x.CompanyId == actor.CompanyId && x.CycleId == cycle.Id && x.DeletedAt == null && x.ArchivedAt == null
                && x.PublishedVersionId != null && (x.Kind == "CORPORATE" || (assignees.Length == 1 && x.OwnerEmployeeId == assignees[0])), ct))
                throw new AppraisalRuleException(Loc.T("Select an accessible published KPI from this cycle."));
        }
        var series = input.Repeat > 1 ? (Guid?)Guid.NewGuid() : null;
        var created = new List<AppraisalTask>();
        foreach (var assignee in assignees)
            for (var i = 0; i < input.Repeat; i++)
            {
                var offset = i * input.EveryDays;
                var due = input.DueDate.AddDays(offset);
                created.Add(new()
                {
                    CompanyId = actor.CompanyId, EmployeeId = assignee, AssignerId = team ? actor.EmployeeId : null,
                    CycleId = input.CycleId, GoalId = input.GoalId, Title = title, Description = input.Description?.Trim() ?? "",
                    Priority = input.Priority, StartDate = input.StartDate.AddDays(offset), OriginalDue = due, DueDate = due,
                    Weight = input.Weight, SeriesId = series, CreatedBy = actor.UserId, RequestId = input.RequestId,
                    Occurrence = i, ChangedAt = DateTimeOffset.UtcNow,
                    Files = files.Select(x => new AppraisalTaskFile { Name = x.Name, Data = x.Data }).ToList()
                });
            }
        db.AddRange(created);
        await db.SaveChangesAsync(ct);
        foreach (var task in created)
        {
            audit.Record(nameof(AppraisalTask), AuditAction.Create, task.Id, "Task calendar: create",
                new { companyId = actor.CompanyId, task.EmployeeId, task.CycleId, task.Weight, task.OriginalDue });
            if (team) Queue(db, task, "assigned", DateTimeOffset.UtcNow);
        }
        await db.SaveChangesAsync(ct);
        return created[0].Id;
    }

    private static void ValidateDates(DateOnly start, DateOnly due)
    {
        if (start.Year < 1900 || due.Year > 9997 || start > due)
            throw new AppraisalRuleException(Loc.T("Enter valid start and due dates."));
    }

    public static void Queue(HrmsDbContext db, AppraisalTask task, string operation, DateTimeOffset now)
    {
        db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(AppraisalTask),
            EntityId = task.Id, State = operation, CreatedAt = now, NextAttemptAt = now });
    }
}
