using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class AppraisalNotificationPolicy
{
    public static async Task<bool> AssignmentNoticeVisibleAsync(HrmsDbContext db, NotificationRecipient r,
        ModuleAccess? permission, long? employee, CancellationToken ct)
    {
        var parts = r.State.Split(':');
        if (!db.CompanyAuthorizationEnabled || permission is not { CanViewSensitive: true, IsSystemAccount: false }
            || !employee.HasValue || parts.Length != 3 || !long.TryParse(parts[1], out var intendedEmployee)
            || employee.Value != intendedEmployee
            || !await db.Employees.AnyAsync(e => e.Id == employee && e.CompanyId == r.CompanyId
                && e.IsActive && e.DeletedAt == null, ct)) return false;
        var hr = parts[0] == "hr";
        if (hr ? r.ModuleSlug != "staff-scorecard" || permission.DataScope != "COMPANY"
            : parts[0] != "reviewer" || !AppraisalAuthorization.IsTeam(r.ModuleSlug)) return false;

        var appraisal = await db.Set<Appraisal>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == r.EntityId &&
            a.WorkflowVersion == 2 && a.DeletedAt == null && a.WorkflowState != "CANCELLED" &&
            db.Set<AppraisalCycle>().Any(c => c.Id == a.AppraisalCycleId && c.CompanyId == r.CompanyId && c.DeletedAt == null), ct);
        if (appraisal == null) return false;
        var assigned = (hr ? appraisal.AssignedHrEmployeeId : appraisal.SupervisorId) == employee;
        return parts[2] == (assigned ? "REASSIGNED" : "UNASSIGNED");
    }

    public static async Task<bool> VisibleAsync(HrmsDbContext db, NotificationRecipient r, ModuleAccess? permission, long? employee, CancellationToken ct)
    {
        if (!db.CompanyAuthorizationEnabled || permission == null || permission.IsSystemAccount || !AppraisalAuthorization.IsReview(r.ModuleSlug)) return false;
        var a = await db.Set<Appraisal>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == r.EntityId && a.DeletedAt == null && db.Set<AppraisalCycle>().Any(c => c.Id == a.AppraisalCycleId && c.CompanyId == r.CompanyId && c.DeletedAt == null), ct);
        if (a == null) return false;
        if (AppraisalAuthorization.IsOwn(r.ModuleSlug)) return employee == a.EmployeeId;
        if (!permission.CanViewSensitive) return false;
        if (AppraisalAuthorization.IsTeam(r.ModuleSlug)) return employee == a.SupervisorId;
        return r.ModuleSlug == "staff-scorecard" && permission.DataScope == "COMPANY";
    }
    public static async Task<bool> OpenAsync(HrmsDbContext db, NotificationRecipient r, ModuleAccess? p, long? employee, CancellationToken ct)
    {
        if (!await VisibleAsync(db, r, p, employee, ct)) return false;
        var a = await db.Set<Appraisal>().AsNoTracking().SingleAsync(a => a.Id == r.EntityId, ct);
        if (r.State != $"{a.ReviewRevision}:{a.WorkflowState}") return false;
        var stage = AppraisalTransitions.Stage(a.WorkflowState, a.ReleasedAt);
        if (!await db.Set<AppraisalCycle>().AnyAsync(c => c.Id == a.AppraisalCycleId && (c.WorkflowState == "OPEN" || (c.WorkflowState == "CLOSED" && (stage == "FINALIZED" || stage == "RELEASED"))), ct)) return false;
        bool Action(string code) => p!.AllowedActions.Contains("appraisal." + code);
        return stage switch
        {
            "GOAL_DRAFT" => employee == a.EmployeeId && p!.CanEdit && Action("goals.submit"),
            "GOALS_PENDING" => employee == a.SupervisorId && employee != a.EmployeeId && p!.CanApprove && Action("goals.agree"),
            "SELF_ASSESSMENT" => employee == a.EmployeeId && p!.CanEdit && Action("self.submit"),
            "MANAGER_REVIEW" => employee == a.SupervisorId && employee != a.EmployeeId && p!.CanEdit && p.CanApprove && Action("manager.submit"),
            "HR_REVIEW" or "FINALIZED" => (!a.AssignedHrEmployeeId.HasValue||employee==a.AssignedHrEmployeeId) && r.ModuleSlug == "staff-scorecard" && employee.HasValue && employee != a.EmployeeId && employee != a.SupervisorId && r.UserId != a.ManagerSubmittedBy && p!.CanApprove && Action("finalize"),
            "RELEASED" => employee == a.EmployeeId && p!.CanEdit && Action("acknowledge"),
            _ => false
        };
    }
}
