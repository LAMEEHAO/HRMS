using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed record InterviewApprovalRouteInfo(
    long? RuleId,
    long? RoleId,
    string RoleName,
    long? ApproverUserId,
    string ApproverName,
    long? AlternateUserId,
    string? AlternateName,
    bool IsConfigured);

public sealed partial class RecruitmentService
{
    public async Task<bool> CanUserApproveInterviewDecisionAsync(long applicationId, long? interviewId, CancellationToken ct)
    {
        // 1. Blind evaluation guard: If the user is on the interview panel and hasn't submitted their scorecard, they cannot approve yet.
        if (await BlindInterviewAsync(applicationId, ct) != null) return false;

        var app = await db.Set<JobApplication>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == applicationId, ct);
        if (app == null) return false;

        long? deptId = null;
        if (app.AppliedPositionId > 0)
        {
            deptId = await db.Positions.Where(p => p.Id == app.AppliedPositionId).Select(p => p.DepartmentId).FirstOrDefaultAsync(ct);
        }
        if (!deptId.HasValue && app.VacancyId > 0)
        {
            deptId = await (from v in db.Set<JobVacancy>()
                            join pos in db.Positions on v.PositionId equals pos.Id
                            where v.Id == app.VacancyId
                            select pos.DepartmentId).FirstOrDefaultAsync(ct);
        }

        var rules = await db.Set<InterviewApprovalRule>().AsNoTracking()
            .Where(r => r.CompanyId == Company && r.IsActive && r.DeletedAt == null)
            .OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);

        var rule = (deptId.HasValue ? rules.FirstOrDefault(r => r.DepartmentId == deptId.Value) : null)
            ?? rules.FirstOrDefault(r => r.DepartmentId == null);

        if (rule != null)
        {
            var actor = security!.Actor;

            // Direct specific approver match
            if (rule.ApproverUserId.HasValue && rule.ApproverUserId.Value == actor) return true;
            if (rule.AlternateUserId.HasValue && rule.AlternateUserId.Value == actor) return true;

            // User group match: whoever is in the user group can approve
            if (await security.IsUserInRoleAsync(actor, rule.RoleId, ct)) return true;

            return false;
        }

        // Fallback: If no custom rule configured, default to Interview Coordinator (Super Admin / HR Manager)
        return await security!.IsInterviewCoordinatorAsync(ct);
    }

    public async Task<InterviewApprovalRouteInfo> GetInterviewApprovalRouteInfoAsync(long applicationId, CancellationToken ct)
    {
        var app = await db.Set<JobApplication>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == applicationId, ct);
        long? deptId = null;
        if (app != null)
        {
            if (app.AppliedPositionId > 0)
            {
                deptId = await db.Positions.Where(p => p.Id == app.AppliedPositionId).Select(p => p.DepartmentId).FirstOrDefaultAsync(ct);
            }
            if (!deptId.HasValue && app.VacancyId > 0)
            {
                deptId = await (from v in db.Set<JobVacancy>()
                                join pos in db.Positions on v.PositionId equals pos.Id
                                where v.Id == app.VacancyId
                                select pos.DepartmentId).FirstOrDefaultAsync(ct);
            }
        }

        var rules = await db.Set<InterviewApprovalRule>().AsNoTracking()
            .Where(r => r.CompanyId == Company && r.IsActive && r.DeletedAt == null)
            .OrderByDescending(r => r.UpdatedAt ?? r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(ct);

        var rule = (deptId.HasValue ? rules.FirstOrDefault(r => r.DepartmentId == deptId.Value) : null)
            ?? rules.FirstOrDefault(r => r.DepartmentId == null);

        if (rule != null)
        {
            var roleName = await db.Roles.Where(r => r.Id == rule.RoleId).Select(r => r.RoleName).FirstOrDefaultAsync(ct) ?? "Configured User Group";
            string approverName = "Any member in user group";
            if (rule.ApproverUserId.HasValue)
            {
                var u = await (from usr in db.Users
                               join emp in db.Employees on usr.EmployeeId equals emp.Id into emps
                               from emp in emps.DefaultIfEmpty()
                               where usr.Id == rule.ApproverUserId.Value
                               select emp != null ? emp.FullName : usr.Email).FirstOrDefaultAsync(ct);
                approverName = u ?? "Assigned approver";
            }

            string? altName = null;
            if (rule.AlternateUserId.HasValue)
            {
                var u = await (from usr in db.Users
                               join emp in db.Employees on usr.EmployeeId equals emp.Id into emps
                               from emp in emps.DefaultIfEmpty()
                               where usr.Id == rule.AlternateUserId.Value
                               select emp != null ? emp.FullName : usr.Email).FirstOrDefaultAsync(ct);
                altName = u ?? "Alternate approver";
            }

            return new InterviewApprovalRouteInfo(rule.Id, rule.RoleId, roleName, rule.ApproverUserId, approverName, rule.AlternateUserId, altName, true);
        }

        return new InterviewApprovalRouteInfo(null, null, "Interview Coordinators (HR Manager / Super Admin)", null, "Any coordinator", null, null, false);
    }

    public async Task<long> SaveInterviewApprovalRuleAsync(
        long? id,
        string? rowVersion,
        long? departmentId,
        long roleId,
        long? approverUserId,
        long? alternateUserId,
        bool isActive,
        CancellationToken ct) => await lifecycle.TransactionAsync(async () =>
    {
        if (roleId <= 0) throw new RecruitmentFieldRuleException("RoleId", Loc.T("Select a valid user group for the approval rule."));
        if (!await db.Roles.AnyAsync(r => r.Id == roleId && r.IsActive && r.DeletedAt == null, ct))
            throw new RecruitmentFieldRuleException("RoleId", Loc.T("Selected user group is not active."));

        if (approverUserId.HasValue && !await security!.IsUserInRoleAsync(approverUserId.Value, roleId, ct))
            throw new RecruitmentFieldRuleException("ApproverUserId", Loc.T("Primary approver must belong to the selected user group."));

        if (alternateUserId.HasValue && !await security!.IsUserInRoleAsync(alternateUserId.Value, roleId, ct))
            throw new RecruitmentFieldRuleException("AlternateUserId", Loc.T("Alternate approver must belong to the selected user group."));

        InterviewApprovalRule rule;
        bool created = false;

        if (id.HasValue && id.Value > 0)
        {
            var loaded = await db.Set<InterviewApprovalRule>()
                .SingleOrDefaultAsync(r => r.Id == id.Value && r.CompanyId == Company && r.DeletedAt == null, ct)
                ?? throw new EmployeeRuleException(Loc.T("Interview approval rule not found."));

            if (loaded.DepartmentId == departmentId)
            {
                rule = loaded;
                if (!string.IsNullOrWhiteSpace(rowVersion)) Version(rule, rowVersion);
                rule.Version++;
            }
            else
            {
                // The user switched the scope in the dropdown. Keep the loaded rule intact,
                // and resolve/create the rule for the newly selected department/scope.
                var targetRule = await db.Set<InterviewApprovalRule>()
                    .Where(r => r.CompanyId == Company && r.DepartmentId == departmentId && r.DeletedAt == null)
                    .OrderByDescending(r => r.Id)
                    .FirstOrDefaultAsync(ct);
                if (targetRule != null)
                {
                    rule = targetRule;
                    rule.Version++;
                    created = false;
                }
                else
                {
                    created = true;
                    rule = new InterviewApprovalRule
                    {
                        CompanyId = Company,
                        Version = 1,
                        CreatedAt = Now
                    };
                    db.Add(rule);
                }
            }
        }
        else
        {
            var existing = await db.Set<InterviewApprovalRule>()
                .Where(r => r.CompanyId == Company && r.DepartmentId == departmentId && r.DeletedAt == null)
                .OrderByDescending(r => r.Id)
                .FirstOrDefaultAsync(ct);
            if (existing != null)
            {
                rule = existing;
                rule.Version++;
                created = false;
            }
            else
            {
                created = true;
                rule = new InterviewApprovalRule
                {
                    CompanyId = Company,
                    Version = 1,
                    CreatedAt = Now
                };
                db.Add(rule);
            }
        }

        rule.DepartmentId = departmentId;
        rule.RoleId = roleId;
        rule.ApproverUserId = approverUserId;
        rule.AlternateUserId = alternateUserId;
        rule.IsActive = isActive;
        Stamp(rule, created);

        // Deactivate any duplicate active rules for this scope to maintain strict uniqueness
        var duplicateActive = await db.Set<InterviewApprovalRule>()
            .Where(r => r.CompanyId == Company && r.DepartmentId == departmentId && r.Id != rule.Id && r.DeletedAt == null)
            .ToListAsync(ct);
        foreach (var dup in duplicateActive)
        {
            dup.IsActive = false;
            dup.DeletedAt = Now;
        }

        await db.SaveChangesAsync(ct);
        audit.Record("Interview approval rule", created ? AuditAction.Create : AuditAction.Update, rule.Id,
            created ? "Created interview approval rule" : "Updated interview approval rule",
            new { companyId = Company, rule.DepartmentId, rule.RoleId, rule.ApproverUserId, rule.AlternateUserId, rule.Version });

        return rule.Id;
    }, ct);
}
