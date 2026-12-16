using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Services;

public static class FeedbackNotificationPolicy
{
    public const string ReadyType = "FeedbackReady";

    public static long? RoundId(string state) => long.TryParse(state, out var id) ? id : null;

    public static async Task<bool> MilestoneVisibleAsync(HrmsDbContext db, NotificationRecipient recipient,
        ModuleAccess? permission, long? employee, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || permission == null || !employee.HasValue ||
            !await db.Employees.AnyAsync(e => e.Id == employee && e.CompanyId == recipient.CompanyId
                && e.IsActive && e.DeletedAt == null, ct)) return false;
        if (recipient.EntityType == nameof(FeedbackSummary))
        {
            return recipient.ModuleSlug == "my-appraisal" &&
                await (from summary in db.Set<FeedbackSummary>()
                       join round in db.Set<FeedbackRound>() on summary.RoundId equals round.Id
                       where summary.Id == recipient.EntityId && summary.EmployeeId == employee
                           && round.CompanyId == recipient.CompanyId
                       select summary.Id).AnyAsync(ct);
        }

        if (recipient.ModuleSlug != "appraisal-360" ||
            permission is not { CanViewSensitive: true, CanApprove: true, DataScope: "COMPANY" }) return false;
        var roundId = RoundId(recipient.State);
        var target = await (from assignment in db.Set<FeedbackAssignment>()
                            join round in db.Set<FeedbackRound>() on assignment.RoundId equals round.Id
                            where assignment.Id == recipient.EntityId && round.Id == roundId
                                && round.CompanyId == recipient.CompanyId && round.State == "OPEN"
                            select new { assignment.RoundId, assignment.EmployeeId }).SingleOrDefaultAsync(ct);
        if (target == null) return false;
        var assignments = db.Set<FeedbackAssignment>().Where(a => a.RoundId == target.RoundId);
        return !await assignments.AnyAsync(a => a.EmployeeId == employee || a.ReviewerId == employee, ct)
            && !await db.Set<FeedbackSummary>().AnyAsync(s => s.RoundId == target.RoundId && s.EmployeeId == target.EmployeeId, ct)
            && !await assignments.AnyAsync(a => a.EmployeeId == target.EmployeeId && a.SubmittedAt == null, ct)
            && await assignments.Where(a => a.EmployeeId == target.EmployeeId && a.SubmittedAt != null)
                .GroupBy(a => a.Perspective).AnyAsync(group => group.Count() >= 3, ct);
    }

    public static async Task<bool> VisibleAsync(HrmsDbContext db, NotificationRecipient recipient, ModuleAccess? permission, long? employee, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || permission == null || !employee.HasValue) return false;
        var task = await (from assignment in db.Set<FeedbackAssignment>().AsNoTracking()
                          join round in db.Set<FeedbackRound>() on assignment.RoundId equals round.Id
                          where assignment.Id == recipient.EntityId && round.CompanyId == recipient.CompanyId && assignment.ReviewerId == employee && round.State != "DRAFT"
                          select new { round.Kind }).SingleOrDefaultAsync(ct);
        return task != null && recipient.ModuleSlug == (task.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews") &&
            await db.Employees.AnyAsync(e => e.Id == employee && e.CompanyId == recipient.CompanyId && e.IsActive && e.DeletedAt == null, ct);
    }
    public static async Task<bool> OpenAsync(HrmsDbContext db, NotificationRecipient recipient, ModuleAccess? permission, long? employee, CancellationToken ct) =>
        permission?.CanEdit == true && await VisibleAsync(db, recipient, permission, employee, ct) &&
        await (from a in db.Set<FeedbackAssignment>() join r in db.Set<FeedbackRound>() on a.RoundId equals r.Id
               where a.Id == recipient.EntityId && a.SubmittedAt == null && r.State == "OPEN" select a.Id).AnyAsync(ct);
}
