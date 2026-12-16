using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class NotificationRouter
{
    private async Task AppraisalAssignmentAsync(NotificationEvent e, CancellationToken ct)
    {
        var parts = e.State.Split(':');
        if (parts.Length != 3 || !long.TryParse(parts[1], out var employee) || parts[2] is not ("UNASSIGNED" or "REASSIGNED")) return;
        var company = await (from review in db.Set<Appraisal>()
                             join cycle in db.Set<AppraisalCycle>() on review.AppraisalCycleId equals cycle.Id
                             where review.Id == e.EntityId && review.DeletedAt == null && cycle.DeletedAt == null
                             select (long?)cycle.CompanyId).SingleOrDefaultAsync(ct);
        if (company == null) return;
        var users = await db.Users.Where(u => u.EmployeeId == employee && u.IsActive && u.DeletedAt == null && u.LockedAt == null)
            .Select(u => u.Id).ToListAsync(ct);
        var template = AppraisalEmail.Templates.Single(t => t.Event == parts[2]);
        string[] modules = parts[0] == "hr" ? ["staff-scorecard"] : AppraisalAuthorization.AssignedAppraisalRoutes;
        foreach (var user in users)
        foreach (var module in modules)
        {
            var probe = new NotificationRecipient { UserId = user, CompanyId = company.Value, EntityType = e.EntityType,
                EntityId = e.EntityId, ModuleSlug = module, State = e.State };
            if (!await access.CanViewAsync(probe, ct)) continue;
            await Add(e, user, company.Value, "appraisal", template.Subject, template.Message, module,
                e.EntityType, e.EntityId, e.State, false, null, false, ct, emailTemplate: AppraisalEmail.Prefix + template.Event);
            break;
        }
    }

    private async Task AppraisalAsync(NotificationEvent e, CancellationToken ct)
    {
        var a = await db.Set<Appraisal>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == e.EntityId && x.WorkflowVersion == 2 && x.DeletedAt == null, ct);
        if (a == null) return;
        var state = $"{a.ReviewRevision}:{a.WorkflowState}";
        var eventParts = e.State.Split(':', 3);
        if (e.State != state && !e.State.StartsWith(state + ":", StringComparison.Ordinal)) return;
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
        // When a stage is re-entered before routing, only the latest handoff is current.
        if (e.Id != 0 && await db.NotificationEvents.AnyAsync(later =>
            later.EntityType == nameof(Appraisal) && later.EntityId == a.Id && later.Id > e.Id &&
            (later.State == state || later.State.StartsWith(state + ":")), ct)) return;
        var template = eventParts.Length == 3 ? eventParts[2] : stage;
        var title = AppraisalEmail.Templates.Single(t => t.Event == template).Subject;
        var zone = CompanyTimeService.Resolve(await db.Companies.Where(c => c.Id == cycle.CompanyId).Select(c => c.Timezone).SingleAsync(ct));
        DateTimeOffset? deadline = due.HasValue ? new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(due.Value.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Unspecified), zone)) : null;
        foreach (var user in users)
        {
            foreach (var module in modules)
            {
                var probe = new NotificationRecipient { UserId = user, CompanyId = cycle.CompanyId, EntityType = nameof(Appraisal), EntityId = a.Id, ModuleSlug = module, State = state, RequiresAction = true };
                if (!await access.CanViewAsync(probe, ct) || !await access.IsOpenAsync(probe, ct)) continue;
                await Add(e, user, cycle.CompanyId, "appraisal", title, "Sign in to review your assigned appraisal task.", module, nameof(Appraisal), a.Id, state, true, deadline, false, ct,
                    $"appraisal:{a.Id}:{e.OperationId}:{user}", AppraisalEmail.Prefix + template);
                break;
            }
        }
    }
}
