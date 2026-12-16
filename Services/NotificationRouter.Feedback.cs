using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
namespace HrmsLogin.Services;

public sealed partial class NotificationRouter
{
    private async Task FeedbackMilestoneAsync(NotificationEvent e, CancellationToken ct)
    {
        var released = e.EntityType == nameof(FeedbackSummary);
        var target = released
            ? await (from summary in db.Set<FeedbackSummary>()
                     join round in db.Set<FeedbackRound>() on summary.RoundId equals round.Id
                     where summary.Id == e.EntityId
                     select new { summary.RoundId, summary.EmployeeId, round.CompanyId, round.CycleId }).SingleOrDefaultAsync(ct)
            : await (from assignment in db.Set<FeedbackAssignment>()
                     join round in db.Set<FeedbackRound>() on assignment.RoundId equals round.Id
                     where assignment.Id == e.EntityId && round.State == "OPEN"
                     select new { assignment.RoundId, assignment.EmployeeId, round.CompanyId, round.CycleId }).SingleOrDefaultAsync(ct);
        if (target == null) return;

        var users = released
            ? await db.Users.Where(u => u.EmployeeId == target.EmployeeId && u.IsActive && u.DeletedAt == null && u.LockedAt == null)
                .Select(u => u.Id).ToListAsync(ct)
            : await db.UserRoles.Where(role => role.CompanyId == target.CompanyId)
                .Select(role => role.UserId).Distinct().ToListAsync(ct);
        var stage = released ? "FEEDBACK_RELEASED" : "FEEDBACK_READY";
        var template = AppraisalEmail.Templates.Single(t => t.Event == stage);
        var appraisalId = released && target.CycleId > 0
            ? await db.Set<Appraisal>().Where(a => a.AppraisalCycleId == target.CycleId && a.EmployeeId == target.EmployeeId
                && a.DeletedAt == null && a.WorkflowState != "CANCELLED").Select(a => (long?)a.Id).FirstOrDefaultAsync(ct)
            : null;
        var state = released ? appraisalId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "RELEASED"
            : target.RoundId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var user in users)
        {
            await Add(e, user, target.CompanyId, "appraisal", template.Subject, template.Message,
                released ? "my-appraisal" : "appraisal-360", e.EntityType, e.EntityId, state, !released, null, false, ct,
                $"feedback:{stage}:{target.RoundId}:{target.EmployeeId}:{user}", AppraisalEmail.Prefix + stage);
        }
    }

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
            await Add(e, user, task.Round.CompanyId, "appraisal", reminder ? "Feedback review reminder" : "Feedback review ready", "Open the 360° Feedback tab in Assigned to Me to share your feedback.", module, nameof(FeedbackAssignment), e.EntityId, "OPEN", true, due, false, ct, reminder ? $"feedback-reminder:{e.Id}:{user}" : $"feedback:{e.EntityId}:{user}",
                AppraisalEmail.Prefix + (reminder ? "FEEDBACK_REMINDER" : "FEEDBACK_ASSIGNED"));
        }
    }
}
