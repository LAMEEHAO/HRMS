using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class NotificationRouter
{
    private async Task AppraisalAsync(NotificationEvent e, CancellationToken ct)
    {
        var a = await db.Set<Appraisal>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == e.EntityId && x.WorkflowVersion == 2 && x.DeletedAt == null, ct);
        if (a == null || e.State != $"{a.ReviewRevision}:{a.WorkflowState}") return;
        var cycle = await db.Set<AppraisalCycle>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == a.AppraisalCycleId && c.DeletedAt == null, ct); if (cycle == null) return;
        var stage = AppraisalTransitions.Stage(a.WorkflowState, a.ReleasedAt);
        var users = new List<long>(); string[] modules; DateOnly? due;
        if (stage is "GOAL_DRAFT" or "SELF_ASSESSMENT" or "RELEASED")
        {
            users = await db.Users.Where(u => u.EmployeeId == a.EmployeeId && u.IsActive && u.LockedAt == null && u.DeletedAt == null).Select(u => u.Id).ToListAsync(ct);
            modules = ["my-appraisal", "self-assessment", "my-scorecard"]; due = a.WorkflowState == "GOAL_DRAFT" ? cycle.GoalsDue : a.WorkflowState == "SELF_ASSESSMENT" ? cycle.SelfDue : null;
        }
        else if (a.WorkflowState is "GOALS_PENDING" or "MANAGER_REVIEW")
        {
            users = await db.Users.Where(u => u.EmployeeId == a.SupervisorId && u.IsActive && u.LockedAt == null && u.DeletedAt == null).Select(u => u.Id).ToListAsync(ct);
            modules = ["team-appraisals", "review-subordinates", "team-scorecards"]; due = a.WorkflowState == "GOALS_PENDING" ? cycle.GoalsDue : cycle.ManagerDue;
        }
        else if (stage is "HR_REVIEW" or "FINALIZED")
        {
            users = a.AssignedHrEmployeeId is { } hrEmployee ? await db.Users.Where(u=>u.EmployeeId==hrEmployee&&u.IsActive&&u.DeletedAt==null&&u.LockedAt==null).Select(u=>u.Id).ToListAsync(ct) : await db.UserRoles.Where(r => r.CompanyId == cycle.CompanyId).Select(r => r.UserId).Distinct().ToListAsync(ct); modules = ["staff-scorecard"]; due = stage == "HR_REVIEW" ? cycle.FinalizationDue : null;
        }
        else return;
        var title = stage switch { "GOAL_DRAFT" => "Appraisal goals ready to prepare", "GOALS_PENDING" => "Goal agreement required", "SELF_ASSESSMENT" => "Self-assessment ready", "MANAGER_REVIEW" => "Manager appraisal review required", "HR_REVIEW" => "Appraisal ready for HR finalization", "FINALIZED" => "Appraisal ready for result release", "RELEASED" => "Appraisal result available", _ => "Appraisal updated" };
        var zone = CompanyTimeService.Resolve(await db.Companies.Where(c => c.Id == cycle.CompanyId).Select(c => c.Timezone).SingleAsync(ct));
        DateTimeOffset? deadline = due.HasValue ? new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(due.Value.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified), zone)) : null;
        foreach (var user in users)
        {
            foreach (var module in modules)
            {
                var probe = new NotificationRecipient { UserId = user, CompanyId = cycle.CompanyId, EntityType = nameof(Appraisal), EntityId = a.Id, ModuleSlug = module, State = e.State, RequiresAction = true };
                if (!await access.CanViewAsync(probe, ct) || !await access.IsOpenAsync(probe, ct)) continue;
                await Add(e, user, cycle.CompanyId, "appraisal", title, "Sign in to review your assigned appraisal task.", module, nameof(Appraisal), a.Id, e.State, true, deadline, false, ct,
                    $"appraisal:{a.Id}:{a.ReviewRevision}:{a.WorkflowState}:{user}"+(a.WorkflowState=="HR_REVIEW"?$":hr:{e.OperationId}":"")); break;
            }
        }
    }
}
