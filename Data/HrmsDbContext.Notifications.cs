using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Ot = HrmsLogin.Models.EmployeeDetails.EmployeeOvertimePay;

namespace HrmsLogin.Data;

public sealed partial class HrmsDbContext
{
    // State-only whitelist. Editing notes, salaries or other personal fields does not
    // create notification payloads. A null options dependency disables capture in tools.
    private static readonly Dictionary<Type, string[]> NotificationFields = new()
    {
        [typeof(JobRequisition)] = ["StatusId", "FirstApproverId", "SecondApproverId", "DeletedAt"],
        [typeof(JobRequisitionApproval)] = ["Decision"],
        [typeof(RequisitionHrRoute)] = ["Stage", "Revision", "ReviewerUserId", "ManagementUserId"],
        [typeof(JobApplication)] = ["StatusId", "ConvertedEmployeeId", "DeletedAt"],
        [typeof(ApplicantFillUpForm)] = ["Status", "SubmittedAt", "AssignedRecruiterUserId", "DeletedAt"],
        [typeof(ApplicationInterview)] = ["StatusId", "ScheduledStart", "ScheduledEnd", "CalendarSequence", "DecisionDueDate", "FeedbackLockedAt", "EvaluationsReleasedAt", "OnHoldAt", "DeletedAt"],
        [typeof(ApplicationInterviewer)] = ["InterviewerUserId", "InterviewerEmployeeId", "WaivedAt", "DeletedAt"],
        [typeof(InterviewFeedback)] = ["SubmittedAt", "DeletedAt"],
        [typeof(ApplicationDecision)] = ["DecisionId"],
        [typeof(JobOffer)] = ["StatusId", "AcceptedAt", "RejectedAt", "DeletedAt"],
        [typeof(OnboardingCase)] = ["StatusId", "AssignedHrUserId", "CompletedAt", "DeletedAt"],
        [typeof(OnboardingTask)] =
        [
            "StatusId",
            "AssignedToUserId",
            "CompletedAt",
            "DueDate",
            "DeletedAt",
        ],
        [typeof(LeaveApplication)] = ["Status", "ApproverUserId"],
        [typeof(PayrollRun)] = ["Status"],
        [typeof(AssetAssignment)] = ["ReturnDate", "ExpectedReturnDate", "EmployeeId"],
        [typeof(AssetMaintenance)] = ["Status", "CompletionDate"],
        [typeof(Ot)] = ["Status"],
        [typeof(ClaimApplication)] = ["Status"],
        [typeof(PayrollErrorReport)] = ["Status"],
    };

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        SaveChangesAsync(acceptAllChangesOnSuccess, CancellationToken.None)
            .GetAwaiter()
            .GetResult();

    public override Task<int> SaveChangesAsync(CancellationToken ct = default) =>
        SaveChangesAsync(true, ct);

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken ct = default
    )
    {
        ChangeTracker.DetectChanges();
        if(ChangeTracker.Entries().Any(e=>e.Entity is SystemEmailTemplateVersion && e.State is EntityState.Modified or EntityState.Deleted)
            || ChangeTracker.Entries().Any(e=>e.Entity is SystemEmailTemplate && e.State==EntityState.Deleted))
            throw new InvalidOperationException("Email template history cannot be changed or deleted. Create a new draft revision instead.");
        if (ChangeTracker.Entries().Any(e => (e.Entity is AuditLog or PayrollAuditLog)
            && e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit records are append-only; editing or deleting them is prohibited.");
        var changes = ChangeTracker
            .Entries()
            .Where(e =>
                NotificationFields.TryGetValue(e.Entity.GetType(), out var fields)
                && (
                    e.State == EntityState.Added
                    || (
                        e.State == EntityState.Modified && fields.Any(f => e.Property(f).IsModified)
                    )
                )
            )
            .ToList();
        // A child offer/decision/form transition already explains its parent's status
        // change. Keep a single recruiter update/email for that business operation.
        changes = changes
            .Where(e =>
                e.Entity is not JobApplication app
                || !changes.Any(child =>
                    child.Entity is JobOffer offer && offer.ApplicationId == app.Id
                    || child.Entity is ApplicationDecision decision
                        && decision.ApplicationId == app.Id
                    || child.Entity is ApplicantFillUpForm form
                        && form.ApplicationId == app.Id
                        && form.Status is not ("FILLUP_INVITED" or "FILLUP_IN_PROGRESS")
                )
            )
            .ToList();
        if (notificationOptions?.Value.Enabled != true || changes.Count == 0)
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);

        var operation = Guid.NewGuid();
        var snapshots = ChangeTracker
            .Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e =>
                (
                    Entry: e,
                    State: e.State,
                    Current: e.CurrentValues.Clone(),
                    Original: e.OriginalValues.Clone(),
                    Temporary: e.Properties.Where(p => p.IsTemporary)
                        .Select(p => p.Metadata.Name)
                        .ToArray()
                )
            )
            .ToList();
        var pending = new List<NotificationEvent>();
        async Task<int> SaveAtomic()
        {
            var ownsTransaction = Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction
                ? await Database.BeginTransactionAsync(ct)
                : null;
            var commitAttempted = false;
            var count = 0;
            try
            {
                count = await base.SaveChangesAsync(true, ct);
                var now = DateTimeOffset.UtcNow;
                foreach (var entry in changes)
                {
                    var key = entry.Metadata.FindPrimaryKey()!.Properties.Single().Name;
                    var state = entry.Entity switch
                    {
                        JobRequisition x => x.StatusId.ToString(), JobRequisitionApproval x => x.Decision,
                        RequisitionHrRoute x => x.Stage + ":" + x.Revision,
                        JobApplication x => x.StatusId.ToString(), ApplicantFillUpForm x => x.Status,
                        ApplicationInterview x => $"{x.StatusId}:{x.CalendarSequence}", JobOffer x => x.StatusId.ToString(),
                        LeaveApplication x => x.Status, PayrollRun x => x.Status ?? "",
                        AssetAssignment x => x.ReturnDate.HasValue ? "RETURNED" : "ASSIGNED",
                        AssetMaintenance x => x.Status,
                        OnboardingTask x => x.CompletedAt.HasValue ? "COMPLETED" : "OPEN",
                        OnboardingCase x => x.CompletedAt.HasValue ? "COMPLETED" : "OPEN",
                        Ot x => x.Status,
                        ClaimApplication x => x.Status,
                        PayrollErrorReport x => x.Status,
                        _ => "UPDATED",
                    };
                    pending.Add(
                        new NotificationEvent
                        {
                            OperationId = operation,
                            EntityType = entry.Entity.GetType().Name,
                            EntityId = Convert.ToInt64(entry.Property(key).CurrentValue),
                            State = state,
                            CreatedAt = now,
                            NextAttemptAt = now,
                        }
                    );
                }
                NotificationEvents.AddRange(pending);
                await base.SaveChangesAsync(true, ct);
                if (transaction != null)
                {
                    commitAttempted = true;
                    await transaction.CommitAsync(ct);
                }
                return count;
            }
            catch
            {
                if (commitAttempted)
                {
                    // A dropped connection during COMMIT may mean success. Verify the
                    // transaction's stable operation marker before replaying an identity insert.
                    try
                    {
                        await using var verification = new HrmsDbContext(
                            new DbContextOptionsBuilder<HrmsDbContext>()
                                .UseSqlServer(Database.GetConnectionString())
                                .Options
                        );
                        if (
                            await verification.NotificationEvents.AnyAsync(
                                x => x.OperationId == operation,
                                CancellationToken.None
                            )
                        )
                            return count;
                    }
                    catch (Exception ex)
                    {
                        throw new NotificationCommitUnknownException(
                            "The transaction outcome could not be verified. Check the saved record before retrying.",
                            ex
                        );
                    }
                }
                // Preserve caller edits and concurrency originals on rollback/retry.
                foreach (var item in pending)
                    Entry(item).State = EntityState.Detached;
                pending.Clear();
                foreach (var s in snapshots)
                {
                    s.Entry.State = EntityState.Detached;
                    s.Entry.CurrentValues.SetValues(s.Current);
                    s.Entry.State = s.State;
                    s.Entry.OriginalValues.SetValues(s.Original);
                    foreach (var field in s.Temporary)
                        s.Entry.Property(field).IsTemporary = true;
                }
                throw;
            }
        }
        var result =
            Database.CurrentTransaction != null
                ? await SaveAtomic()
                : await Database.CreateExecutionStrategy().ExecuteAsync(SaveAtomic);
        if (!acceptAllChangesOnSuccess)
        {
            foreach (var s in snapshots)
            {
                s.Entry.State = s.State;
                s.Entry.OriginalValues.SetValues(s.Original);
            }
        }
        return result;
    }

    private sealed class NotificationCommitUnknownException(string message, Exception inner)
        : Exception(message, inner);
}
