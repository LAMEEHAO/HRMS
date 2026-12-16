using HrmsLogin.Services.Localization;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed class AppraisalEdit
{
    public long Id { get; set; }
    public string RollupMode { get; set; } = "MANUAL";
    public decimal? Numerator { get; set; }
    public decimal? Denominator { get; set; }
    public string? Version { get; set; }
    public Guid OperationId { get; set; } = Guid.NewGuid();
    [StringLength(1000)] public string? Reason { get; set; }
    [StringLength(20)] public string? ReopenFor { get; set; }
    [StringLength(8000)] public string? Comments { get; set; }
    [MaxLength(100)] public List<long> EmployeeIds { get; set; } = [];
    public long EmployeeId { get; set; }
    public long? HrFinalizerId { get; set; }
    public long ReviewerId { get; set; }
    public long CycleId { get; set; }
    public bool SetCycleManagers { get; set; }
    public List<long> CycleManagerIds { get; set; } = [];
    public long TemplateVersionId { get; set; }
    [StringLength(100)] public string? Code { get; set; } = "";
    [StringLength(200)] public string? Name { get; set; } = "";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public DateOnly GoalsDue { get; set; }
    public DateOnly SelfDue { get; set; }
    public DateOnly ManagerDue { get; set; }
    public DateOnly FinalizationDue { get; set; }
    public List<AppraisalSectionDraft> Sections { get; set; } = [];
    public List<AppraisalInputDraft> Inputs { get; set; } = [];
    public long? FormId { get; set; }
    public long GoalId { get; set; }
    public long? SectionId { get; set; }
    public long? ParentVersionId { get; set; }
    public long? BranchId { get; set; }
    [StringLength(2000)] public string? Description { get; set; }
    [StringLength(20)] public string Direction { get; set; } = "HIGHER";
    [StringLength(50)] public string? Unit { get; set; } = "";
    public decimal Target { get; set; } = 1;
    public decimal Weight { get; set; }
    public bool IsRequired { get; set; } = true;
    public DateOnly DueDate { get; set; }
    public decimal? Actual { get; set; }
}
public sealed class AppraisalSectionDraft
{
    [StringLength(200)] public string Name { get; set; } = "";
    [StringLength(20)] public string Kind { get; set; } = "RATING";
    public decimal Weight { get; set; }
    public List<AppraisalCriterionDraft> Criteria { get; set; } = [];
}
public sealed class AppraisalCriterionDraft
{
    [StringLength(200)] public string Name { get; set; } = "";
    [StringLength(1000)] public string? Description { get; set; }
    [StringLength(2000)] public string? Guidance { get; set; }
    public decimal Weight { get; set; }
    public decimal Minimum { get; set; }
    public decimal Maximum { get; set; } = 5;
    public bool IsRequired { get; set; } = true;
}
public sealed class AppraisalInputDraft
{
    public long? CriterionId { get; set; }
    public long? GoalVersionId { get; set; }
    public decimal? Value { get; set; }
    public bool NotApplicable { get; set; }
    [StringLength(1000)] public string? NotApplicableReason { get; set; }
    [StringLength(8000)] public string? Comments { get; set; }
}

public sealed partial class AppraisalService(HrmsDbContext db, AppraisalAuthorization authorization,
    IHrmsAuditWriter audit, IConfiguration config, ICompanyTimeService time)
{
    public bool Enabled => config.GetValue<bool>("KpiAppraisal:Enabled");
    public async Task<bool> ReadyAsync(CancellationToken ct = default) => await db.Database.SqlQueryRaw<int>(
        "SELECT CASE WHEN OBJECT_ID('dbo.kpi_workflow_migrations','U') IS NULL OR OBJECT_ID('dbo.appraisal_kpi_measurements','U') IS NULL OR COL_LENGTH('dbo.appraisal_review_versions','requires_release') IS NULL OR COL_LENGTH('dbo.appraisal_cycles','cycle_managers_json') IS NULL THEN 0 ELSE 1 END AS Value").SingleAsync(ct) == 1;
    public Task<AppraisalActor> AccessAsync(string slug, CancellationToken ct = default) => authorization.DemandAsync(slug, ct);
    public async Task<string?> AssignedReviewerRouteAsync(AppraisalActor register, long id, CancellationToken ct)
    {
        if (register.Access.RouteSlug != "staff-scorecard" || !register.EmployeeId.HasValue) return null;
        var record = await Review(id, register, ct);
        if (!Enabled || record.WorkflowVersion == 1 || record.SupervisorId != register.EmployeeId ||
            record.EmployeeId == register.EmployeeId || record.WorkflowState is not ("GOALS_PENDING" or "MANAGER_REVIEW"))
            return null;
        if ((await Cycle(record.AppraisalCycleId, register, ct)).WorkflowState != "OPEN") return null;

        foreach (var route in new[] { "team-appraisals", "review-subordinates", "team-scorecards" })
        {
            AppraisalActor candidate;
            try { candidate = await AccessAsync(route, ct); }
            catch (UnauthorizedAccessException) { continue; }
            if (candidate.CompanyId != register.CompanyId || candidate.EmployeeId != register.EmployeeId ||
                !candidate.Access.CanViewSensitive) continue;

            var access = candidate.Access;
            var actionable = record.WorkflowState == "GOALS_PENDING"
                ? access.CanApprove && (access.AllowedActions.Contains("appraisal.goals.agree") ||
                    access.AllowedActions.Contains("appraisal.goals.return"))
                : access.CanEdit || (access.CanApprove && access.AllowedActions.Contains("appraisal.return"));
            if (actionable) return route;
        }
        return null;
    }

    private async Task<long> Status(string code, CancellationToken ct) => await (from v in db.ReferenceValues
                                                                                 join t in db.ReferenceTypes on v.ReferenceTypeId equals t.Id
                                                                                 where t.TypeCode == "APPRAISAL_STATUS" && v.CompanyId == null && v.ValueCode == code && v.IsActive && v.DeletedAt == null
                                                                                 select v.Id).SingleAsync(ct);
    private async Task<long> FormStatus(string code, CancellationToken ct) => await (from v in db.ReferenceValues
                                                                                     join t in db.ReferenceTypes on v.ReferenceTypeId equals t.Id
                                                                                     where t.TypeCode == "APPRAISAL_FORM_STATUS" && v.CompanyId == null && v.ValueCode == code && v.IsActive && v.DeletedAt == null
                                                                                     select v.Id).SingleAsync(ct);
    private static string Required(string? value, string label, int max = 1000)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max || value.Any(c => char.IsControl(c) && c != '\r' && c != '\n' && c != '\t')) throw new AppraisalRuleException(Loc.T("Enter {0} (up to {1} characters).", label, max));
        return value.Trim();
    }
    private static void CheckVersion(byte[] actual, string? expected)
    {
        if (string.IsNullOrEmpty(expected) || !string.Equals(Convert.ToBase64String(actual), expected, StringComparison.Ordinal))
            throw new AppraisalRuleException(Loc.T("This record changed. Refresh it before saving; your changes have not been applied."));
    }
    private void Stamp(object entity, AppraisalActor actor, bool created = false)
    {
        var entry = db.Entry(entity); var now = DateTimeOffset.UtcNow;
        if (created) { entry.Property("CreatedAt").CurrentValue = now; entry.Property("CreatedBy").CurrentValue = actor.UserId; }
        entry.Property("UpdatedAt").CurrentValue = now; entry.Property("UpdatedBy").CurrentValue = actor.UserId;
    }
    private void Audit(string entity, long id, string operation, AppraisalActor actor, object? before = null, object? after = null)
        => audit.Record(entity, operation.StartsWith("Create", StringComparison.Ordinal) ? AuditAction.Create : AuditAction.Update, id, "Appraisal: " + operation, new { operation, actorEmployeeId = actor.EmployeeId, companyId = actor.CompanyId, before, after });
    private IQueryable<AppraisalCycle> Cycles(long company) => db.Set<AppraisalCycle>().Where(x => x.CompanyId == company && x.DeletedAt == null);
    private IQueryable<Appraisal> Reviews(long company) => db.Set<Appraisal>().Where(x => x.DeletedAt == null && Cycles(company).Any(c => c.Id == x.AppraisalCycleId));
    private async Task<AppraisalCycle> Cycle(long id, AppraisalActor actor, CancellationToken ct) => await Cycles(actor.CompanyId).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException();
    private async Task<Appraisal> Review(long id, AppraisalActor actor, CancellationToken ct)
    {
        var a = await Reviews(actor.CompanyId).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException();
        AppraisalAuthorization.Record(actor, a); return a;
    }
    private static void NewWorkflow(Appraisal a)
    { if (a.WorkflowVersion != 2) throw new AppraisalRuleException(Loc.T("Historical appraisals are read-only. Create a new cycle for the new workflow.")); }
    private async Task ActiveStaff(long employee, long company, CancellationToken ct)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employee && e.CompanyId == company && e.IsActive && e.DeletedAt == null, ct)
            || !await db.Users.AnyAsync(u => u.EmployeeId == employee && u.IsActive && u.DeletedAt == null && u.LockedAt == null, ct))
            throw new AppraisalRuleException(Loc.T("Choose an active company employee with an active, unlocked linked login account."));
    }
    public async Task<long> ExecuteAsync(string slug, string operation, AppraisalEdit input, CancellationToken ct = default)
    {
        Validator.ValidateObject(input, new ValidationContext(input), true);
        if (!Enabled || !await ReadyAsync(ct)) throw new AppraisalRuleException(Loc.T("The KPI workflow is not enabled or its approved migration has not been installed."));
        long result = 0;
        try
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear(); await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
                var actor = await AccessAsync(slug, ct);
                // A committed transition can be safely retried with the same form operation ID.
                if (input.OperationId == Guid.Empty) throw new AppraisalRuleException(Loc.T("Refresh this form before submitting."));
                var prior = await db.Set<AppraisalReviewVersion>().AsNoTracking().SingleOrDefaultAsync(v => v.OperationId == input.OperationId, ct);
                if (prior != null)
                {
                    if (prior.CreatedBy != actor.UserId || prior.AppraisalId != input.Id) throw new UnauthorizedAccessException();
                    var existing = await Review(prior.AppraisalId, actor, ct); NewWorkflow(existing);
                    var replay = operation switch { "submit-self" => ("SELF", "self.submit", "edit", AppraisalAuthorization.IsOwn(slug)), "submit-manager" => ("MANAGER", "manager.submit", "approve", AppraisalAuthorization.IsTeam(actor.Access.RouteSlug)), "finalize" => ("FINAL", "finalize", "approve", slug == "staff-scorecard"), "release-result" => ("RELEASE", "finalize", "approve", slug == "staff-scorecard"), "acknowledge" => ("ACKNOWLEDGEMENT", "acknowledge", "edit", AppraisalAuthorization.IsOwn(slug)), _ => ("", "", "", false) };
                    if (!replay.Item4 || prior.Kind != replay.Item1) throw new UnauthorizedAccessException();
                    AppraisalAuthorization.Operation(actor, replay.Item3, replay.Item2); result = existing.Id; await tx.CommitAsync(ct); return;
                }
                result = operation switch
                {
                    "save-cycle" => await SaveCycle(actor, input, ct),
                    "open-cycle" or "close-cycle" or "reopen-cycle" => await CycleTransition(actor, operation, input, ct),
                    "save-template" => await SaveTemplate(actor, input, ct),
                    "revise-template" => await ReviseTemplate(actor, input, ct),
                    "publish-template" or "retire-template" => await TemplateTransition(actor, operation, input, ct),
                    "assign" => await Assign(actor, input, ct),
                    "assign-many" => await AssignMany(actor, input, ct),
                    "assign-finalizer" => await AssignFinalizer(actor,input,ct),
                    "save-objective" or "publish-objective" or "objective-progress" or "archive-objective" => await Objective(actor, operation, input, ct),
                    "save-goal" => await SaveGoal(actor, input, ct),
                    "remove-goal" => await RemoveGoal(actor, input, ct),
                    "save-inputs" => await SaveInputs(actor, input, ct),
                    _ => await Transition(actor, operation, input, ct)
                };
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            });
            return result;
        }
        catch (UnauthorizedAccessException)
        {
            db.ChangeTracker.Clear(); audit.Record("AppraisalAccessDenied", AuditAction.Update, input.Id, "Appraisal action denied", new { slug, operation, outcome = "Denied" });
            await db.SaveChangesAsync(ct); throw;
        }
        catch (AppraisalRuleException)
        {
            db.ChangeTracker.Clear(); audit.Record("Appraisal", AuditAction.Update, input.Id, "Appraisal operation rejected", new { slug, operation, outcome = "Rejected" });
            await db.SaveChangesAsync(ct); throw;
        }
        catch (DbUpdateConcurrencyException) { throw new AppraisalRuleException(Loc.T("Another user changed this record. Refresh before trying again.")); }
        catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && sql.Number is 2601 or 2627)
        { throw new AppraisalRuleException(Loc.T("A matching record already exists or this form was already submitted. Refresh the list before trying again.")); }
    }
    private async Task SetState(Appraisal a, string next, AppraisalActor actor, string reason, CancellationToken ct, string? emailEvent = null)
    {
        var old = a.WorkflowState; var oldStatus = a.StatusId; a.WorkflowState = next; a.StatusId = await Status(next, ct); Stamp(a, actor);
        var changedAt = DateTimeOffset.UtcNow;
        db.Add(new AppraisalStatusHistory { AppraisalId = a.Id, OldStatusId = oldStatus, NewStatusId = a.StatusId, ChangedBy = actor.UserId, Remarks = Required(reason, Loc.T("a transition reason")), ChangedAt = changedAt });
        Audit("Appraisal", a.Id, next, actor, new { state = old, revision = a.ReviewRevision }, new { state = next, revision = a.ReviewRevision, reason });
        db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = nameof(Appraisal), EntityId = a.Id, State = $"{a.ReviewRevision}:{next}" + (emailEvent == null ? "" : ":" + emailEvent), CreatedAt = changedAt, NextAttemptAt = DateTimeOffset.UtcNow });
    }
    private void QueueAssignmentNotice(Appraisal appraisal, string audience, long? employee, bool previous)
    {
        if (!employee.HasValue) return;
        db.NotificationEvents.Add(new() { OperationId = Guid.NewGuid(), EntityType = AppraisalEmail.AssignmentType,
            EntityId = appraisal.Id, State = $"{audience}:{employee}:{(previous ? "UNASSIGNED" : "REASSIGNED")}",
            CreatedAt = DateTimeOffset.UtcNow, NextAttemptAt = DateTimeOffset.UtcNow });
    }

    private async Task Snapshot(Appraisal a, string kind, AppraisalEdit input, AppraisalActor actor, object payload, CancellationToken ct)
    {
        db.Add(new AppraisalReviewVersion
        {
            AppraisalId = a.Id,
            Revision = a.ReviewRevision,
            Kind = kind,
            RequiresRelease = kind == "FINAL",
            OperationId = input.OperationId,
            CreatedBy = actor.UserId,
            PayloadJson = JsonSerializer.Serialize(new { scoringVersion = 2, revision = a.ReviewRevision, actorUserId = actor.UserId, actorEmployeeId = actor.EmployeeId, payload })
        });
        await db.SaveChangesAsync(ct);
    }
}
