using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class EmployeeLifecycleService
{
    private Task<ScheduledEmployeeAssignment?> PendingAssignmentAsync(long employeeId, CancellationToken ct) =>
        db.ScheduledEmployeeAssignments.SingleOrDefaultAsync(
            s => s.CompanyId == CompanyId && s.EmployeeId == employeeId && s.CompletedAt == null, ct);

    private static void CheckScheduledVersion(ScheduledEmployeeAssignment? pending, string? version)
    {
        if (version != (pending == null ? null : Convert.ToBase64String(pending.RowVersion)))
            throw new EmployeeRuleException(Loc.T("The scheduled assignment has changed. Open Assignment history and try again."));
    }

    public static LifecycleInput ToAssignmentInput(ScheduledEmployeeAssignment entry, string employeeVersion) => new()
    {
        EmployeeId = entry.EmployeeId,
        RowVersion = employeeVersion,
        ScheduledVersion = Convert.ToBase64String(entry.RowVersion),
        BranchId = entry.BranchId,
        PositionId = entry.PositionId,
        SuperiorId = entry.SuperiorId,
        ReasonId = entry.ReasonId,
        Remarks = entry.Remarks,
        EffectiveDate = entry.EffectiveDate,
        AcknowledgeWarning = entry.AcknowledgeWarning
    };

    private void SaveSchedule(Employee employee, LifecycleInput input, long reasonId,
        ScheduledEmployeeAssignment? pending, EmployeeAssignmentHistory? current)
    {
        var entry = pending ?? new ScheduledEmployeeAssignment { CompanyId = CompanyId, EmployeeId = employee.Id };
        var before = pending == null ? null : ScheduledAuditValues(pending, "Scheduled");
        if (pending == null) db.ScheduledEmployeeAssignments.Add(entry);
        entry.EffectiveDate = input.EffectiveDate;
        entry.BranchId = input.BranchId;
        entry.PositionId = input.PositionId;
        entry.SuperiorId = input.SuperiorId;
        entry.ReasonId = reasonId;
        entry.Remarks = input.Remarks;
        entry.AcknowledgeWarning = input.AcknowledgeWarning;
        entry.AssignmentVersion = current?.RowVersion;
        entry.RequestedAt = DateTimeOffset.UtcNow;
        entry.RequestedBy = Actor;
        audit.Record("EmployeeAssignment", AuditAction.Update, employee.Id,
            pending == null ? "Employee assignment scheduled." : "Scheduled employee assignment edited.",
            new { companyId = CompanyId, before, after = ScheduledAuditValues(entry, "Scheduled") });
    }

    private static object ScheduledAuditValues(ScheduledEmployeeAssignment entry, string scheduleStatus) =>
        new { ScheduleStatus = scheduleStatus, entry.EffectiveDate, entry.BranchId, entry.PositionId, entry.SuperiorId, entry.ReasonId };

    public Task CancelScheduleAsync(long employeeId, string version, CancellationToken ct) => TransactionAsync(async () =>
    {
        var pending = await PendingAssignmentAsync(employeeId, ct)
            ?? throw new EmployeeRuleException(Loc.T("This assignment is no longer scheduled."));
        CheckScheduledVersion(pending, version);
        pending.CompletedAt = DateTimeOffset.UtcNow;
        audit.Record("EmployeeAssignment", AuditAction.Update, employeeId, "Scheduled employee assignment cancelled.",
            new { companyId = CompanyId, before = ScheduledAuditValues(pending, "Scheduled"), after = ScheduledAuditValues(pending, "Cancelled") });
        return true;
    }, ct);

    public async Task ApplyScheduledAssignmentAsync(ScheduledEmployeeAssignment due, CancellationToken ct)
    {
        using var scope = ScopedContext(due.CompanyId, due.RequestedBy);
        try
        {
            await ChangeAsync(new LifecycleInput(), due, ct);
        }
        catch (EmployeeRuleException ex)
        {
            await TransactionAsync(async () =>
            {
                var pending = await PendingAssignmentAsync(due.EmployeeId, ct);
                if (pending == null || pending.Id != due.Id || !pending.RowVersion.SequenceEqual(due.RowVersion))
                    return false;

                pending.CompletedAt = DateTimeOffset.UtcNow;
                pending.Failure = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                if (pending.RequestedBy.HasValue)
                    db.NotificationEvents.Add(new NotificationEvent
                    {
                        OperationId = Guid.NewGuid(),
                        EntityType = nameof(ScheduledEmployeeAssignment),
                        EntityId = pending.Id,
                        State = "FAILED",
                        CreatedAt = pending.CompletedAt.Value,
                        NextAttemptAt = pending.CompletedAt.Value
                    });
                audit.Record("EmployeeAssignment", AuditAction.Update, due.EmployeeId, "Scheduled employee assignment needs attention.",
                    new { companyId = CompanyId, before = ScheduledAuditValues(pending, "Scheduled"), after = ScheduledAuditValues(pending, "Needs attention") });
                return true;
            }, ct);
        }
    }
}
