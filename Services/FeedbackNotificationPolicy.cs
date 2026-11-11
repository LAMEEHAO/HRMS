using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Services;

public static class FeedbackNotificationPolicy
{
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
