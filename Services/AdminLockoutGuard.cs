using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

/// <summary>
/// Enforces the enterprise RBAC safety rule: the system must never allow zero active
/// administrators. Any action (removing a member, deactivating a group, deleting a group)
/// that would reduce the count of eligible active administrators to zero is rejected.
/// </summary>
public sealed class AdminLockoutGuard(
    HrmsDbContext db,
    ICompanyTimeService? companyTime = null) : IAdminLockoutGuard
{
    private const string AccessRightSetupCode = "ACCESS_RIGHT_SETUP";

    public async Task<int> GetEligibleAdminCountAsync(CancellationToken cancellationToken = default)
    {
        if (db.CompanyAuthorizationEnabled)
            return (await ScopedAdministrationSafety.AdministratorsAsync(db, db.PlatformPermissionEditor ? null : db.AuthorizationCompanyId, cancellationToken))
                .Select(a => a.UserId).Distinct().Count();
        var today = await GetTodayAsync(cancellationToken);
        var adminRoleIds = await GetAdminRoleIdsAsync(cancellationToken);
        if (adminRoleIds.Count == 0) return 0;

        return await (
            from ur in db.UserRoles
            join u in db.Users on ur.UserId equals u.Id
            where adminRoleIds.Contains(ur.RoleId)
              && ur.ValidFrom <= today
              && (ur.ValidUntil == null || ur.ValidUntil >= today)
              && u.IsActive
              && u.DeletedAt == null
              && u.LockedAt == null
              && (u.EmployeeId == null || !db.Employees.Any(e => e.Id == u.EmployeeId.Value && e.DeletedAt != null))
            select u.Id
        ).Distinct().CountAsync(cancellationToken);
    }

    public async Task<bool> WouldRemoveLastEligibleAdminAsync(
        long userId, long? removingFromRoleId = null, CancellationToken cancellationToken = default)
    {
        if (db.CompanyAuthorizationEnabled)
        {
            var admins = await ScopedAdministrationSafety.AdministratorsAsync(db, db.PlatformPermissionEditor ? null : db.AuthorizationCompanyId, cancellationToken);
            return admins.Any(a => a.UserId == userId) && !admins.Any(a => a.UserId != userId || (removingFromRoleId.HasValue && a.RoleId != removingFromRoleId.Value));
        }
        var today = await GetTodayAsync(cancellationToken);
        var adminRoleIds = await GetAdminRoleIdsAsync(cancellationToken);
        if (adminRoleIds.Count == 0) return false;

        // Verify if userId is currently an eligible administrator
        var userIsEligibleAdmin = await (
            from ur in db.UserRoles
            join u in db.Users on ur.UserId equals u.Id
            where u.Id == userId
              && adminRoleIds.Contains(ur.RoleId)
              && ur.ValidFrom <= today
              && (ur.ValidUntil == null || ur.ValidUntil >= today)
              && u.IsActive
              && u.DeletedAt == null
              && u.LockedAt == null
              && (u.EmployeeId == null || !db.Employees.Any(e => e.Id == u.EmployeeId.Value && e.DeletedAt != null))
            select u.Id
        ).AnyAsync(cancellationToken);

        if (!userIsEligibleAdmin) return false;

        // If removing from a specific group, check whether userId still retains admin rights through another group
        if (removingFromRoleId.HasValue)
        {
            var retainsOtherAdminRole = await (
                from ur in db.UserRoles
                where ur.UserId == userId
                  && ur.RoleId != removingFromRoleId.Value
                  && adminRoleIds.Contains(ur.RoleId)
                  && ur.ValidFrom <= today
                  && (ur.ValidUntil == null || ur.ValidUntil >= today)
                select ur.Id
            ).AnyAsync(cancellationToken);

            if (retainsOtherAdminRole)
            {
                // The user still has administrative rights through another active group
                return false;
            }
        }

        // Count all other distinct eligible administrators
        var otherAdminCount = await (
            from ur in db.UserRoles
            join u in db.Users on ur.UserId equals u.Id
            where ur.UserId != userId
              && adminRoleIds.Contains(ur.RoleId)
              && ur.ValidFrom <= today
              && (ur.ValidUntil == null || ur.ValidUntil >= today)
              && u.IsActive
              && u.DeletedAt == null
              && u.LockedAt == null
              && (u.EmployeeId == null || !db.Employees.Any(e => e.Id == u.EmployeeId.Value && e.DeletedAt != null))
            select u.Id
        ).Distinct().CountAsync(cancellationToken);

        return otherAdminCount == 0;
    }

    public async Task<bool> WouldGroupActionRemoveLastEligibleAdminAsync(
        long roleId, CancellationToken cancellationToken = default)
    {
        if (db.CompanyAuthorizationEnabled)
            return await ScopedAdministrationSafety.RemovingRoleLocksAnyScopeAsync(db, roleId, cancellationToken);
        var today = await GetTodayAsync(cancellationToken);
        var adminRoleIds = await GetAdminRoleIdsAsync(cancellationToken);
        if (!adminRoleIds.Contains(roleId)) return false;

        var otherAdminRoleIds = adminRoleIds.Where(id => id != roleId).ToList();
        if (otherAdminRoleIds.Count == 0) return true;

        var remainingAdminCount = await (
            from ur in db.UserRoles
            join u in db.Users on ur.UserId equals u.Id
            where otherAdminRoleIds.Contains(ur.RoleId)
              && ur.ValidFrom <= today
              && (ur.ValidUntil == null || ur.ValidUntil >= today)
              && u.IsActive
              && u.DeletedAt == null
              && u.LockedAt == null
              && (u.EmployeeId == null || !db.Employees.Any(e => e.Id == u.EmployeeId.Value && e.DeletedAt != null))
            select u.Id
        ).Distinct().CountAsync(cancellationToken);

        return remainingAdminCount == 0;
    }

    private async Task<List<long>> GetAdminRoleIdsAsync(CancellationToken cancellationToken)
    {
        return await (
            from rmp in db.RoleModulePermissions
            join m in db.Modules on rmp.ModuleId equals m.Id
            join r in db.Roles on rmp.RoleId equals r.Id
            where m.ModuleCode == AccessRightSetupCode
              && rmp.CanView
              && rmp.CanEdit
              && rmp.CompanyId == null
              && r.IsActive
              && r.DeletedAt == null
            select r.Id
        ).Distinct().ToListAsync(cancellationToken);
    }

    private async Task<DateOnly> GetTodayAsync(CancellationToken cancellationToken)
    {
        return companyTime is not null
            ? await companyTime.GetTodayAsync(cancellationToken)
            : DateOnly.FromDateTime(DateTime.UtcNow);
    }
}
