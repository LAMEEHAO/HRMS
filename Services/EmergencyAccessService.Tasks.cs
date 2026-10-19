using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed partial class EmergencyAccessService
{
    private async Task<EmergencyAccessSession> ActiveAsync(HrmsDbContext db, Guid id, EmergencyTask task, CancellationToken ct)
    {
        var s = await SessionAsync(db, id, ct);
        var cookie = Http.Request.Cookies[CookieName];
        if (s.State != "ACTIVE" || s.UserId != Actor || s.LoginBindingHash != Binding || s.ExpiresAt <= Now
            || !await StillEligibleAsync(db, s, ct) || (s.Tasks & task) != task || cookie is not { Length: 64 }
            || !TokenMatches(s.SecretHash, cookie)) throw new EmergencyDeniedException("task_denied");
        return s;
    }
    public Task<object> DiagnosticsAsync(Guid id, CancellationToken ct) => CommandAsync<object>("diagnostics", async (db, token) =>
    {
        var s = await ActiveAsync(db, id, EmergencyTask.Diagnostics, token);
        // Deliberately no connection strings, account listings, salaries, system setting
        // values, raw exceptions or application secrets in the diagnostics response.
        var result = new
        {
            companyId = Company,
            databaseReachable = await db.Database.CanConnectAsync(token),
            sessionId = s.Id,
            expiresAt = s.ExpiresAt,
            allowedTasks = s.Tasks.ToString()
        };
        Audit(db, "Redacted diagnostics viewed", id); return result;
    }, ct, id);

    private async Task<UserAccount> TargetAsync(HrmsDbContext db, EmergencyAccessSession session, long targetId, CancellationToken ct)
    {
        var target = await UserAsync(db, targetId, ct, allowLocked: true);
        var owner = await UserAsync(db, session.UserId, ct); var approver = await UserAsync(db, session.ApproverUserId ?? 0, ct);
        Independent(owner, target); Independent(approver, target);
        if (target.EmployeeId == null || !await db.Employees.AnyAsync(e => e.Id == target.EmployeeId && e.CompanyId == Company && e.IsActive && e.DeletedAt == null, ct))
            throw new EmergencyDeniedException("ordinary_staff_target_required");
        var roles = db.UserRoles.Where(r => r.UserId == targetId).Select(r => r.RoleId);
        var protectedCodes = navigationOptions.Value.EffectiveSystemAccountRoleCodes.ToArray();
        if (await db.UserRoles.AnyAsync(r => r.UserId == targetId && (protectedCodes.Contains(r.Role.RoleCode)
                || r.Role.RoleCode == "HR_MANAGER" || r.Role.RoleCode == "ADMIN"), ct)
            || await db.RoleModuleActionPermissions.AnyAsync(p => roles.Contains(p.RoleId) && p.IsAllowed, ct)
            || await db.Set<EmergencyAccessGrant>().AnyAsync(g => g.UserId == targetId && g.IsActive, ct)
            || await db.RoleModulePermissions.AnyAsync(p => roles.Contains(p.RoleId) && (p.CanApprove
                || (p.CanEdit || p.CanCreate || p.CanDelete) && db.Modules.Any(m => m.Id == p.ModuleId
                    && (m.RouteSlug == "user-access-group-setup" || m.RouteSlug == "access-right-setup"
                    || m.RouteSlug == "company-access-setup" || m.RouteSlug == "user-group-setup"))), ct))
            throw new EmergencyDeniedException("privileged_target_requires_external_recovery");
        return target;
    }
    public Task<bool> UnlockAsync(Guid sessionId, long targetId, CancellationToken ct) => CommandAsync("unlock", async (db, token) =>
    {
        var s = await ActiveAsync(db, sessionId, EmergencyTask.UnlockAccount, token); var target = await TargetAsync(db, s, targetId, token);
        var before = new { locked = target.LockedAt != null, target.FailedLoginAttempts };
        target.LockedAt = null; target.FailedLoginAttempts = 0; target.UpdatedAt = Now;
        Audit(db, "Staff account unlocked", s.Id, target.Id, new { before, after = new { locked = false, failedLoginAttempts = 0 } }); return true;
    }, ct, sessionId);
    public Task<bool> RevokeLoginsAsync(Guid sessionId, long targetId, CancellationToken ct) => CommandAsync("revoke_logins", async (db, token) =>
    {
        var s = await ActiveAsync(db, sessionId, EmergencyTask.RevokeSessions, token); var target = await TargetAsync(db, s, targetId, token);
        var revocation = await db.Set<EmergencyLoginRevocation>().SingleOrDefaultAsync(r => r.UserId == target.Id, token);
        var previous = revocation?.RevokedAt;
        if (revocation == null) { revocation = new() { UserId = target.Id }; db.Add(revocation); }
        revocation.RevokedAt = Now;
        Audit(db, "Staff login sessions revoked", s.Id, target.Id, new { before = previous, after = Now }); return true;
    }, ct, sessionId);
}

/// <summary>No new user columns. Existing installations still sign in before migration.
/// Once the revocation table exists, revocations apply even when emergency activation is disabled.</summary>
public sealed class EmergencyLoginRevocationChecker(Microsoft.EntityFrameworkCore.DbContextOptions<HrmsDbContext> options)
{
    public async Task<bool> IsRevokedAsync(long userId, DateTimeOffset? issuedAt, CancellationToken ct)
    {
        await using var db = new HrmsDbContext(options);
        var exists = await db.Database.SqlQueryRaw<bool>("SELECT CAST(CASE WHEN OBJECT_ID('dbo.emergency_login_revocations','U') IS NOT NULL THEN 1 ELSE 0 END AS bit) AS [Value]").SingleAsync(ct);
        if (!exists) return false;
        var revoked = await db.Set<EmergencyLoginRevocation>().Where(r => r.UserId == userId).Select(r => (DateTimeOffset?)r.RevokedAt).SingleOrDefaultAsync(ct);
        return revoked != null && (issuedAt == null || issuedAt <= revoked);
    }
}
