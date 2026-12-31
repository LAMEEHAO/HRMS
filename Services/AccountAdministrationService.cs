using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed class AccountAdministrationService(
    HrmsDbContext db,
    INavigationPermissionService navigation,
    ICurrentCompanyContext company,
    ICompanyTimeService companyTime,
    IHrmsAuditWriter audit,
    PasswordLinkService? passwordLinks = null,
    ApprovalNotifier? approvalNotifier = null)
{
    /// <summary>
    /// Emails a fresh 48-hour setup link to the login email stored on the account of an employee
    /// in the current company, for an account that has never set a password. The caller decides
    /// who may use this (the link only ever goes to the account's own mailbox). The link and the
    /// address are not audited; the audit entry records that a link was sent and the outcome.
    /// </summary>
    public async Task<SetupLinkResult> ResendSetupLinkAsync(long employeeId, CancellationToken cancellationToken)
    {
        var companyId = company.RequireCompanyId();
        var account = await (from user in db.Users
            join employee in db.Employees on user.EmployeeId equals employee.Id
            where employee.Id == employeeId && employee.CompanyId == companyId
                && employee.DeletedAt == null && user.DeletedAt == null
            select new { user.Id, user.IsActive, user.PasswordChangedAt }).FirstOrDefaultAsync(cancellationToken)
            ?? throw new EmployeeRuleException(Loc.T("This employee does not have a login account."));
        if (!account.IsActive) throw new EmployeeRuleException(Loc.T("Enable this account before sending a setup link."));
        if (account.PasswordChangedAt is not null)
            throw new EmployeeRuleException(Loc.T("This account has already set a password. The user can reset it with Forgot password on the sign-in page."));

        var result = await (passwordLinks ?? throw new InvalidOperationException("Password link delivery is not available."))
            .SendSetupLinkAsync(account.Id, cancellationToken);
        audit.Record("UserAccount", AuditAction.Update, account.Id, "Password setup link re-sent.",
            new { employeeId, companyId, outcome = result.ToString() });
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }

    public async Task<bool> CanManageAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        if (!long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return false;
        if (db.CompanyAuthorizationEnabled)
            return (await navigation.GetModuleAccessAsync(principal, "employee-list", cancellationToken))?.CanDo("accounts.manage") == true;
        var today = await companyTime.GetTodayAsync(cancellationToken);
        var codes = await db.UserRoles.AsNoTracking()
            .Where(value => value.UserId == actorId && value.ValidFrom <= today
                && (value.ValidUntil == null || value.ValidUntil >= today)
                && value.User.IsActive && value.User.DeletedAt == null && value.User.LockedAt == null
                && value.Role.IsActive && value.Role.DeletedAt == null)
            .Select(value => value.Role.RoleCode)
            .ToListAsync(cancellationToken);
        return codes.Any(navigation.IsSystemRoleCode);
    }

    public async Task SetEnabledAsync(long employeeId, bool enabled, ClaimsPrincipal actor, CancellationToken cancellationToken)
    {
        await ScopedAdministrationSafety.ChangeAsync(db, async ct => { await SetEnabledCoreAsync(employeeId, enabled, actor, ct); return true; }, r => r, cancellationToken);
    }

    private async Task SetEnabledCoreAsync(long employeeId, bool enabled, ClaimsPrincipal actor, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(actor, cancellationToken);
        var companyId = company.RequireCompanyId();
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(value =>
            value.Id == employeeId && value.CompanyId == companyId && value.DeletedAt == null, cancellationToken)
            ?? throw new EmployeeRuleException(Loc.T("Employee is unavailable in the current company."));
        var account = await db.Users.SingleOrDefaultAsync(value => value.EmployeeId == employeeId && value.DeletedAt == null, cancellationToken)
            ?? throw new EmployeeRuleException(Loc.T("This employee does not have a login account."));
        if (long.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)
            && account.Id == actorId && !enabled)
            throw new EmployeeRuleException(Loc.T("You cannot disable the account you are currently using."));
        if (enabled && !employee.IsActive)
            throw new EmployeeRuleException(Loc.T("Reactivate the employee record before enabling this login account."));
        if (account.IsActive == enabled) return;
        if (db.CompanyAuthorizationEnabled && !enabled && await ScopedAdministrationSafety.RemovingUserLocksAnyScopeAsync(db, account.Id, cancellationToken))
            throw new EmployeeRuleException(Loc.T("Assign another usable administrator in every affected scope before disabling this account."));

        var before = new { account.IsActive, account.LockedAt, account.LockReasonId, account.FailedLoginAttempts, account.LoginFailureLockedUntil };
        account.IsActive = enabled;
        if (enabled)
        {
            account.LockedAt = null;
            account.LockReasonId = null;
            account.FailedLoginAttempts = 0;
            account.LoginFailureLockedUntil = null;
        }
        account.UpdatedAt = DateTimeOffset.UtcNow;
        account.UpdatedBy = actorId;
        audit.Record("UserAccount", AuditAction.Update, account.Id,
            enabled ? "Login account enabled by an administrator." : "Login account disabled by an administrator.",
            new { employeeId, companyId, before, after = new { account.IsActive, account.LockedAt, account.LockReasonId, account.FailedLoginAttempts, account.LoginFailureLockedUntil } });
        if (!enabled)
            await ApprovalFlowService.ReassignUnavailableApproversAsync(
                db, audit, approvalNotifier, [account.Id], cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UnlockAsync(long employeeId, ClaimsPrincipal actor, CancellationToken cancellationToken)
    {
        await RequireAdministratorAsync(actor, cancellationToken);
        var companyId = company.RequireCompanyId();
        var account = await (from user in db.Users
            join employee in db.Employees on user.EmployeeId equals employee.Id
            where employee.Id == employeeId && employee.CompanyId == companyId
                && employee.DeletedAt == null && user.DeletedAt == null
            select user).SingleOrDefaultAsync(cancellationToken)
            ?? throw new EmployeeRuleException(Loc.T("This employee does not have a login account."));
        if (!account.IsActive) throw new EmployeeRuleException(Loc.T("Enable this account before unlocking it."));
        if (account.LockedAt is null && account.LoginFailureLockedUntil is null && account.FailedLoginAttempts == 0) return;

        var before = new { account.LockedAt, account.LockReasonId, account.FailedLoginAttempts, account.LoginFailureLockedUntil };
        account.LockedAt = null;
        account.LockReasonId = null;
        account.FailedLoginAttempts = 0;
        account.LoginFailureLockedUntil = null;
        account.UpdatedAt = DateTimeOffset.UtcNow;
        account.UpdatedBy = long.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null;
        audit.Record("UserAccount", AuditAction.Update, account.Id, "Login account unlocked by an administrator.",
            new { employeeId, companyId, before, after = new { account.LockedAt, account.LockReasonId, account.FailedLoginAttempts, account.LoginFailureLockedUntil } });
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task RequireAdministratorAsync(ClaimsPrincipal actor, CancellationToken cancellationToken)
    {
        if (!await CanManageAsync(actor, cancellationToken)) throw new EmployeeRuleException(Loc.T("Administrator access is required to manage login accounts."));
    }
}
