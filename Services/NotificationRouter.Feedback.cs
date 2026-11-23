using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Services;

public sealed partial class NotificationRouter
{
    private async Task FeedbackAsync(NotificationEvent e, CancellationToken ct)
    {
        var task = await (from a in db.Set<FeedbackAssignment>().AsNoTracking()
                          join r in db.Set<FeedbackRound>() on a.RoundId equals r.Id
                          where a.Id == e.EntityId && r.State == "OPEN" && a.SubmittedAt == null
                          select new { Assignment = a, Round = r }).SingleOrDefaultAsync(ct);
        if (task == null || e.State is not ("OPEN" or "REMINDER")) return;
        var reminder = e.State == "REMINDER";
        var module = task.Round.Kind == "PEER" ? "assigned-peer-reviews" : "assigned-360-reviews";
        var users = await db.Users.Where(u => u.EmployeeId == task.Assignment.ReviewerId && u.IsActive && u.DeletedAt == null && u.LockedAt == null).Select(u => u.Id).ToListAsync(ct);
        var zone = CompanyTimeService.Resolve(await db.Companies.Where(c => c.Id == task.Round.CompanyId).Select(c => c.Timezone).SingleAsync(ct));
        var due = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(task.Round.DueDate.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified), zone));
        foreach (var user in users)
        {
            var probe = new NotificationRecipient { UserId = user, CompanyId = task.Round.CompanyId, EntityType = nameof(FeedbackAssignment), EntityId = e.EntityId, ModuleSlug = module, State = "OPEN", RequiresAction = true };
            if (!await access.CanViewAsync(probe, ct) || !await access.IsOpenAsync(probe, ct)) continue;
            await Add(e, user, task.Round.CompanyId, "appraisal", reminder ? "Feedback review reminder" : "Feedback review ready", "Open Assigned Reviews to share your feedback.", module, nameof(FeedbackAssignment), e.EntityId, "OPEN", true, due, false, ct, reminder ? $"feedback-reminder:{e.Id}:{user}" : $"feedback:{e.EntityId}:{user}");
        }
    }
}
