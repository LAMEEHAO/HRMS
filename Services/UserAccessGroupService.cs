using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public interface IUserAccessGroupService
{
    Task<IReadOnlyList<UserAccessListItem>> GetUsersAsync(
        string? search, CancellationToken cancellationToken = default);

    Task<UserAccessDetail?> GetUserAsync(long userId, CancellationToken cancellationToken = default);

    Task<UserAccessSaveResult> SetUserGroupsAsync(
        long userId, IReadOnlyList<long> groupIds, long? primaryGroupId,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default);
}

/// <summary>
/// The user-centric side of group membership: pick a person, see and set every
/// group they belong to. Writes the same dbo.user_roles rows that the
/// group-centric "Manage members" screen writes.
/// </summary>
public sealed class UserAccessGroupService(
    HrmsDbContext db,
    IHrmsAuditWriter audit,
    ICurrentCompanyContext companyContext,
    SystemAccountGuard systemAccounts,
    ICompanyTimeService? companyTime = null,
    IAdminLockoutGuard? lockoutGuard = null,
    UserGroupGrantService? grantPolicy = null) : IUserAccessGroupService
{
    private const string EntityType = "UserAccessGroup";
    private readonly IAdminLockoutGuard _lockoutGuard = lockoutGuard ?? new AdminLockoutGuard(db, companyTime);

    private async Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction != null) return await work(cancellationToken);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work(ct);
            await tx.CommitAsync(ct);
            return result;
        }, cancellationToken);
    }

    // ---------------------------------------------------------------- reads

    public async Task<IReadOnlyList<UserAccessListItem>> GetUsersAsync(
        string? search, CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var users = await db.EligibleCompanyUsers(companyId)
            .Select(u => new { u.Id, u.Email, u.EmployeeId, u.IsActive })
            .ToListAsync(cancellationToken);
        if (users.Count == 0) return [];

        var employeeIds = users.Where(u => u.EmployeeId.HasValue).Select(u => u.EmployeeId!.Value).ToList();
        var employees = await db.Employees.AsNoTracking()
            .Where(e => employeeIds.Contains(e.Id) && e.DeletedAt == null)
            .Select(e => new { e.Id, e.FullName, e.EmployeeNo, e.PositionId, e.DepartmentId, e.CompanyId })
            .ToListAsync(cancellationToken);
        var employeeById = employees.ToDictionary(e => e.Id);

        var positionById = await db.Positions.AsNoTracking()
            .Where(p => employees.Select(e => e.PositionId).Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.PositionTitle, cancellationToken);
        var departmentById = await db.Departments.AsNoTracking()
            .Where(d => employees.Select(e => e.DepartmentId).Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.DepartmentName, cancellationToken);
        var companyById = await db.Companies.AsNoTracking()
            .Where(c => employees.Select(e => e.CompanyId).Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.CompanyCode, cancellationToken);

        var assignments = await db.UserRoles.AsNoTracking()
            .Join(db.Roles.AsNoTracking().Where(r => r.DeletedAt == null),
                ur => ur.RoleId, r => r.Id,
                (ur, r) => new { ur.UserId, ur.IsPrimary, r.RoleName })
            .ToListAsync(cancellationToken);
        var assignmentsByUser = assignments.GroupBy(a => a.UserId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = users.Select(u =>
        {
            var emp = u.EmployeeId.HasValue && employeeById.TryGetValue(u.EmployeeId.Value, out var e) ? e : null;
            assignmentsByUser.TryGetValue(u.Id, out var groups);

            return new UserAccessListItem
            {
                UserId = u.Id,
                Email = u.Email,
                FullName = emp?.FullName,
                EmployeeNo = emp?.EmployeeNo,
                PositionTitle = emp is not null && positionById.TryGetValue(emp.PositionId, out var t) ? t : null,
                Department = emp is not null && departmentById.TryGetValue(emp.DepartmentId, out var d) ? d : null,
                Company = emp is not null && companyById.TryGetValue(emp.CompanyId, out var c) ? c : null,
                CompanyRelationship = emp?.CompanyId == companyId ? "Home company" : "Additional company access",
                IsActive = u.IsActive,
                GroupCount = groups?.Count ?? 0,
                PrimaryGroupName = groups?.FirstOrDefault(g => g.IsPrimary)?.RoleName
            };
        }).ToList();

        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            result = result.Where(u =>
                    u.Email.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (u.FullName ?? string.Empty).Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (u.EmployeeNo ?? string.Empty).Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (u.PositionTitle ?? string.Empty).Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (u.Department ?? string.Empty).Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return result.OrderBy(u => u.DisplayName).ToList();
    }

    public async Task<UserAccessDetail?> GetUserAsync(long userId, CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var user = await db.EligibleCompanyUsers(companyId)
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.Email, u.EmployeeId, u.IsActive })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null) return null;

        var emp = user.EmployeeId.HasValue
            ? await db.Employees.AsNoTracking()
                .Where(e => e.Id == user.EmployeeId.Value && e.DeletedAt == null)
                .Select(e => new { e.FullName, e.EmployeeNo, e.PositionId, e.DepartmentId, e.CompanyId })
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        string? position = null, department = null, company = null;
        if (emp is not null)
        {
            position = await db.Positions.AsNoTracking()
                .Where(p => p.Id == emp.PositionId).Select(p => p.PositionTitle)
                .FirstOrDefaultAsync(cancellationToken);
            department = await db.Departments.AsNoTracking()
                .Where(d => d.Id == emp.DepartmentId).Select(d => d.DepartmentName)
                .FirstOrDefaultAsync(cancellationToken);
            company = await db.Companies.AsNoTracking()
                .Where(c => c.Id == emp.CompanyId).Select(c => c.CompanyCode)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var assigned = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => new { ur.RoleId, ur.IsPrimary })
            .ToListAsync(cancellationToken);
        var assignedById = assigned.ToDictionary(a => a.RoleId, a => a.IsPrimary);

        // System-account groups stay visible but are read-only for everyone who is
        // not a system account; so is a person who already holds one of them.
        var actorIsSystemAccount = await systemAccounts.ActorIsSystemAccountAsync(cancellationToken);
        var systemRoleIds = actorIsSystemAccount
            ? new HashSet<long>()
            : await systemAccounts.SystemRoleIdsAsync(cancellationToken);
        var isProtectedAccount = assignedById.Keys.Any(systemRoleIds.Contains);

        var groups = await db.Roles.AsNoTracking()
            .Where(r => r.DeletedAt == null)
            .OrderBy(r => r.RoleName)
            .Select(r => new
            {
                r.Id, r.RoleCode, r.RoleName, r.IsActive,
                ModuleCount = db.RoleModulePermissions.Count(p => p.CompanyId == companyId
                    && p.RoleId == r.Id && p.CanView)
            })
            .ToListAsync(cancellationToken);

        return new UserAccessDetail
        {
            UserId = user.Id,
            Email = user.Email,
            FullName = emp?.FullName,
            EmployeeNo = emp?.EmployeeNo,
            PositionTitle = position,
            Department = department,
            Company = company,
            IsActive = user.IsActive,
            IsProtectedAccount = isProtectedAccount,
            Groups = groups.Select(g => new UserGroupAssignment
            {
                GroupId = g.Id,
                GroupCode = g.RoleCode,
                GroupName = g.RoleName,
                IsGroupActive = g.IsActive,
                ModuleCount = g.ModuleCount,
                IsAssigned = assignedById.ContainsKey(g.Id),
                IsPrimary = assignedById.TryGetValue(g.Id, out var isPrimary) && isPrimary,
                IsLocked = isProtectedAccount || systemRoleIds.Contains(g.Id)
            }).ToList()
        };
    }

    // -------------------------------------------------------------- mutations

    public Task<UserAccessSaveResult> SetUserGroupsAsync(long userId, IReadOnlyList<long> groupIds, long? primaryGroupId,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => SetUserGroupsCoreAsync(userId, groupIds, primaryGroupId, actingUserId, canEdit, ct), r => r.Succeeded, cancellationToken);

    private async Task<UserAccessSaveResult> SetUserGroupsCoreAsync(
        long userId, IReadOnlyList<long> groupIds, long? primaryGroupId,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default)
    {
        if (!canEdit)
            return UserAccessSaveResult.Fail(Loc.T("You do not have permission to change group assignments."));

        var companyId = companyContext.CompanyId;
        var user = await db.EligibleCompanyUsers(companyId)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null) return UserAccessSaveResult.Fail(Loc.T("That user no longer exists."));

        var desired = groupIds.Distinct().ToList();

        var existing = await db.UserRoles
            .Where(ur => ur.UserId == userId)
            .ToListAsync(cancellationToken);
        var existingIds = existing.Select(ur => ur.RoleId).ToHashSet();
        if (db.CompanyAuthorizationEnabled)
        {
            if (grantPolicy == null) return UserAccessSaveResult.Fail(Loc.T("Membership authorization is unavailable."));
            try { foreach (var id in desired.Except(existingIds)) await grantPolicy.RequireMembershipGrantableAsync(id, cancellationToken); }
            catch (EmployeeRuleException ex) { return UserAccessSaveResult.Fail(ex.Message); }
        }

        // A system-account group grants every right everywhere, so only a system
        // account may assign or remove one, or edit someone who already holds one.
        if (!await systemAccounts.ActorIsSystemAccountAsync(cancellationToken))
        {
            var systemRoleIds = await systemAccounts.SystemRoleIdsAsync(cancellationToken);
            if (existingIds.Overlaps(systemRoleIds))
                return UserAccessSaveResult.Fail(SystemAccountGuard.ProtectedAccountMessage);
            if (desired.Any(systemRoleIds.Contains))
                return UserAccessSaveResult.Fail(SystemAccountGuard.ProtectedGroupMessage);
        }

        // New assignments must target active groups. Existing inactive groups may
        // remain selected long enough for an administrator to review or remove
        // them, but NavigationPermissionService never grants access through them.
        var validGroups = await db.Roles.AsNoTracking()
            .Where(r => desired.Contains(r.Id)
                && r.DeletedAt == null
                && (r.IsActive || existingIds.Contains(r.Id)))
            .Select(r => new { r.Id, r.RoleName, r.IsActive })
            .ToListAsync(cancellationToken);
        var validIds = validGroups.Select(g => g.Id).ToHashSet();
        var groupNameById = validGroups.ToDictionary(g => g.Id, g => g.RoleName);

        var unavailableIds = desired.Where(id => !validIds.Contains(id)).ToList();
        if (unavailableIds.Count > 0)
        {
            return UserAccessSaveResult.Fail(
                Loc.T("One or more selected groups are inactive or no longer exist. Reload the page and choose active groups."));
        }

        // Safety rail: an administrator must not strip their own access.
        if (actingUserId is { } acting && acting == userId && validIds.Count == 0)
        {
            return UserAccessSaveResult.Fail(
                Loc.T("You cannot remove yourself from every group. Ask another administrator to do it."));
        }

        var toAdd = validIds.Except(existingIds).ToList();
        var toRemove = existing.Where(ur => !validIds.Contains(ur.RoleId)).ToList();

        var wouldLoseLastAdmin = toRemove.Count > 0 && await _lockoutGuard.WouldRemoveLastEligibleAdminAsync(userId, null, cancellationToken);
        if (wouldLoseLastAdmin && db.CompanyAuthorizationEnabled)
        {
            var keepsAdmin = await (from permission in db.RoleModulePermissions join module in db.Modules on permission.ModuleId equals module.Id
                join role in db.Roles on permission.RoleId equals role.Id
                where validIds.Contains(permission.RoleId) && role.IsActive && role.DeletedAt == null && permission.CompanyId == companyId
                    && module.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP" && permission.CanView && permission.CanEdit
                select permission.Id).AnyAsync(cancellationToken);
            wouldLoseLastAdmin = !keepsAdmin;
        }
        if (wouldLoseLastAdmin)
        {
            return UserAccessSaveResult.Fail(
                Loc.T("Cannot remove administrative access from this user. At least one active administrator with Access Right Setup management rights must remain in the system."));
        }

        // Resolve which group should be primary.
        var activeIds = validGroups.Where(group => group.IsActive).Select(group => group.Id).ToHashSet();
        var existingPrimaryId = existing.FirstOrDefault(row => row.IsPrimary && validIds.Contains(row.RoleId))?.RoleId;
        var firstActiveId = activeIds.FirstOrDefault();
        var primary = primaryGroupId is { } p && activeIds.Contains(p)
            ? p
            : existingPrimaryId is { } current && activeIds.Contains(current)
                ? current
                : firstActiveId != 0
                    ? firstActiveId
                    : existingPrimaryId ?? validIds.FirstOrDefault();

        var changes = new List<string>();
        var primaryChanged = false;

        foreach (var row in toRemove)
        {
            changes.Add($"removed {(groupNameById.TryGetValue(row.RoleId, out var n) ? n : $"group {row.RoleId}")}");
        }
        foreach (var id in toAdd)
        {
            changes.Add($"added {groupNameById[id]}");
        }

        var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
            : await companyTime.GetTodayAsync(cancellationToken);

        db.UserRoles.RemoveRange(toRemove);

        foreach (var id in toAdd)
        {
            // Id is left unset: dbo.user_roles has a DB default
            // (DF_user_roles_id = NEXT VALUE FOR seq_user_roles).
            db.UserRoles.Add(new UserRole
            {
                UserId = userId,
                RoleId = id,
                IsPrimary = id == primary,
                ValidFrom = today
            });
        }

        // Keep exactly one primary across the rows that survive.
        foreach (var row in existing.Where(ur => validIds.Contains(ur.RoleId)))
        {
            var shouldBePrimary = row.RoleId == primary;
            if (row.IsPrimary != shouldBePrimary)
            {
                row.IsPrimary = shouldBePrimary;
                primaryChanged = true;
            }
        }

        if (changes.Count == 0 && !primaryChanged)
        {
            return UserAccessSaveResult.Ok([], Loc.T("No changes to save."));
        }

        if (primaryChanged)
        {
            changes.Add($"primary group = {(primary != 0 && groupNameById.TryGetValue(primary, out var pn) ? pn : "none")}");
        }

        return await ExecuteInTransactionAsync(async ct =>
        {
            audit.Record(EntityType, AuditAction.Update, userId,
                $"Updated group assignments for {user.Email}: {string.Join(", ", changes)}.",
                new
                {
                    userId,
                    companyId,
                    email = user.Email,
                    groupIds = validIds.ToList(),
                    primaryGroupId = primary,
                    changes
                });

            await db.SaveChangesAsync(ct);

            return UserAccessSaveResult.Ok(changes,
                Loc.T("Group assignments saved for {0}: {1}.", user.Email, string.Join(", ", changes)));
        }, cancellationToken);
    }
}
