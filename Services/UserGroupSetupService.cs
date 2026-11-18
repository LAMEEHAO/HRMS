using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public interface IUserGroupSetupService
{
    Task<IReadOnlyList<UserGroupListItem>> GetListAsync(
        string? search, string? status, CancellationToken cancellationToken = default);

    Task<UserGroupDetail?> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<UserGroupOperationResult> CreateAsync(
        UserGroupSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);

    Task<UserGroupOperationResult> UpdateAsync(
        UserGroupSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);

    Task<UserGroupOperationResult> SetActiveAsync(
        long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default);

    Task<UserGroupOperationResult> DeleteAsync(
        long id, string? rowVersion, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);

    // ---- members ----

    Task<IReadOnlyList<GroupMember>> GetMembersAsync(
        long groupId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PositionCandidateGroup>> GetCandidatesByPositionAsync(
        long groupId, string? search, long? positionId, CancellationToken cancellationToken = default);

    Task<MemberAssignResult> AddMembersAsync(
        long groupId, IReadOnlyList<long> userIds, MemberAssignMode mode,
        long? actingUserId, bool canManage, CancellationToken cancellationToken = default);

    Task<UserGroupOperationResult> RemoveMemberAsync(
        long groupId, long userId, long? actingUserId, bool canManage, CancellationToken cancellationToken = default);
}

/// <summary>
/// A "user group" is a permission bundle stored in dbo.roles. Access Right Setup
/// will map these groups to modules, and User Access Group Setup will assign users
/// to them. All business rules live here; page models stay thin.
/// </summary>
public sealed partial class UserGroupSetupService(
    HrmsDbContext db,
    IHrmsAuditWriter audit,
    ICurrentCompanyContext companyContext,
    SystemAccountGuard systemAccounts,
    ICompanyTimeService? companyTime = null,
    IAdminLockoutGuard? lockoutGuard = null,
    UserGroupGrantService? grantPolicy = null) : IUserGroupSetupService
{
    private const string EntityType = "UserGroup";
    private readonly IAdminLockoutGuard _lockoutGuard = lockoutGuard ?? new AdminLockoutGuard(db, companyTime);

    /// <summary>
    /// System-account groups (System Developer / Super Admin) grant every right in
    /// every company, so only a system account may change them or their members.
    /// </summary>
    private async Task<bool> IsProtectedFromActorAsync(string roleCode, CancellationToken cancellationToken) =>
        systemAccounts.IsSystemRoleCode(roleCode)
        && !await systemAccounts.ActorIsSystemAccountAsync(cancellationToken);

    [GeneratedRegex("^[A-Z][A-Z0-9_]{2,99}$")]
    private static partial Regex CodeRegex();

    // Runs the given work inside a transaction, compatible with the connection's
    // retrying execution strategy (EnableRetryOnFailure). Calling
    // BeginTransactionAsync directly is not allowed when a retry strategy is set.
    private async Task<UserGroupOperationResult> ExecuteInTransactionAsync(
        Func<CancellationToken, Task<UserGroupOperationResult>> work, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction != null) return await work(cancellationToken);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work(ct);
            if (result.Succeeded) await tx.CommitAsync(ct);
            else await tx.RollbackAsync(ct);
            return result;
        }, cancellationToken);
    }

    // ---------------------------------------------------------------- reads

    public async Task<IReadOnlyList<UserGroupListItem>> GetListAsync(
        string? search, string? status, CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var companyUserIds = db.EligibleCompanyUsers(companyId)
            .Select(user => user.Id);
        var (systemModuleIds, companyModuleIds) =
            await ModuleCatalogPolicy.LoadConfigurableModuleIdsAsync(db, cancellationToken);
        var query = db.Roles.AsNoTracking().Where(r => r.DeletedAt == null);

        var term = search?.Trim();
        if (!string.IsNullOrWhiteSpace(term))
        {
            var pattern = $"%{term}%";
            query = query.Where(r =>
                EF.Functions.Like(r.RoleCode, pattern)
                || EF.Functions.Like(r.RoleName, pattern)
                || (r.Description != null && EF.Functions.Like(r.Description, pattern)));
        }

        if (string.Equals(status, "active", StringComparison.OrdinalIgnoreCase))
            query = query.Where(r => r.IsActive);
        else if (string.Equals(status, "inactive", StringComparison.OrdinalIgnoreCase))
            query = query.Where(r => !r.IsActive);

        return await query
            .OrderBy(r => r.RoleName)
            .Select(r => new UserGroupListItem
            {
                Id = r.Id,
                GroupCode = r.RoleCode,
                GroupName = r.RoleName,
                Description = r.Description,
                IsSystem = r.IsSystemRole,
                IsActive = r.IsActive,
                AssignedUserCount = db.UserRoles.Count(ur => ur.RoleId == r.Id && companyUserIds.Contains(ur.UserId)),
                ModuleCount = db.RoleModulePermissions.Count(p => p.RoleId == r.Id && p.CanView
                    && ((p.CompanyId == null && systemModuleIds.Contains(p.ModuleId))
                        || (companyId != null && p.CompanyId == companyId && companyModuleIds.Contains(p.ModuleId)))),
                CreatedAt = r.CreatedAt,
                UpdatedAt = r.UpdatedAt,
                RowVersion = Convert.ToBase64String(r.RowVersion)
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<UserGroupDetail?> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var companyUserIds = db.EligibleCompanyUsers(companyId)
            .Select(user => user.Id);
        var role = await db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, cancellationToken);
        if (role is null) return null;

        var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
            : await companyTime.GetTodayAsync(cancellationToken);

        var assigned = await db.UserRoles.CountAsync(
            ur => ur.RoleId == id && companyUserIds.Contains(ur.UserId), cancellationToken);
        var activeAssigned = await db.UserRoles.CountAsync(
            ur => ur.RoleId == id
                && companyUserIds.Contains(ur.UserId)
                && (ur.ValidUntil == null || ur.ValidUntil >= today),
            cancellationToken);
        // Current memberships the page cannot list (no employee record, another
        // company). They do not block delete but the admin is warned about them.
        var hiddenActive = await db.UserRoles.CountAsync(
            ur => ur.RoleId == id
                && !companyUserIds.Contains(ur.UserId)
                && (ur.ValidUntil == null || ur.ValidUntil >= today)
                && db.Users.Any(user => user.Id == ur.UserId && user.DeletedAt == null),
            cancellationToken);
        var (systemModuleIds, companyModuleIds) =
            await ModuleCatalogPolicy.LoadConfigurableModuleIdsAsync(db, cancellationToken);
        var moduleCount = await db.RoleModulePermissions
            .CountAsync(p => p.RoleId == id && p.CanView
                && ((p.CompanyId == null && systemModuleIds.Contains(p.ModuleId))
                    || (companyId != null && p.CompanyId == companyId && companyModuleIds.Contains(p.ModuleId))),
                cancellationToken);
        var permissionRows = await db.RoleModulePermissions
            .CountAsync(p => p.CompanyId == companyId && p.RoleId == id, cancellationToken);

        var sampleMembers = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.RoleId == id && companyUserIds.Contains(ur.UserId))
            .OrderBy(ur => ur.Id)
            .Take(5)
            .Join(db.Users.AsNoTracking(), ur => ur.UserId, u => u.Id, (ur, u) => u.Email)
            .ToListAsync(cancellationToken);

        return new UserGroupDetail
        {
            Id = role.Id,
            GroupCode = role.RoleCode,
            GroupName = role.RoleName,
            Description = role.Description,
            IsSystem = role.IsSystemRole,
            IsActive = role.IsActive,
            AssignedUserCount = assigned,
            ActiveAssignedUserCount = activeAssigned,
            HiddenActiveMemberCount = hiddenActive,
            ModuleCount = moduleCount,
            PermissionRowCount = permissionRows,
            CreatedAt = role.CreatedAt,
            UpdatedAt = role.UpdatedAt,
            RowVersion = Convert.ToBase64String(role.RowVersion),
            SampleMembers = sampleMembers
        };
    }

    // -------------------------------------------------------------- mutations

    public Task<UserGroupOperationResult> CreateAsync(UserGroupSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => CreateCoreAsync(input, userId, canEditStructure, ct), r => r.Succeeded, cancellationToken);

    private async Task<UserGroupOperationResult> CreateCoreAsync(
        UserGroupSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default)
    {
        if (!canEditStructure)
            return UserGroupOperationResult.Fail(Loc.T("You do not have permission to create user groups."));

        Normalize(input);
        if (await IsProtectedFromActorAsync(input.GroupCode, cancellationToken))
            return UserGroupOperationResult.FieldFail(nameof(input.GroupCode), SystemAccountGuard.ProtectedGroupMessage);
        var errors = await ValidateAsync(input, isNew: true, cancellationToken);
        if (errors.Count > 0) return UserGroupOperationResult.FieldFail(errors);

        return await ExecuteInTransactionAsync(async ct =>
        {
            // Id is left unset: dbo.roles has a DB default
            // (DF_roles_id = NEXT VALUE FOR seq_roles) and EF maps it as
            // store-generated, so the database assigns it and EF reads it back.
            var role = new Role
            {
                RoleCode = input.GroupCode,
                RoleName = input.GroupName,
                Description = input.Description,
                IsSystemRole = false,
                IsActive = input.IsActive,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = userId
            };
            db.Roles.Add(role);

            try
            {
                // Save first so the database assigns role.Id.
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                return UserGroupOperationResult.FieldFail(
                    nameof(input.GroupCode), Loc.T("This code is already in use."));
            }

            audit.Record(EntityType, AuditAction.Create, role.Id,
                $"Created user group '{role.RoleName}' ({role.RoleCode}).",
                new
                {
                    after = new
                    {
                        role.RoleCode,
                        role.RoleName,
                        role.Description,
                        role.IsActive
                    }
                });
            await db.SaveChangesAsync(ct);

            return UserGroupOperationResult.Ok(role.Id, Loc.T("{0} was created.", role.RoleName));
        }, cancellationToken);
    }

    public Task<UserGroupOperationResult> UpdateAsync(UserGroupSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => UpdateCoreAsync(input, userId, canEditStructure, ct), r => r.Succeeded, cancellationToken);

    private async Task<UserGroupOperationResult> UpdateCoreAsync(
        UserGroupSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default)
    {
        if (input.Id is not { } id)
            return UserGroupOperationResult.Fail(Loc.T("The user group to update was not specified."));

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, cancellationToken);
        if (role is null) return UserGroupOperationResult.Fail(Loc.T("This user group no longer exists."));
        if (await IsProtectedFromActorAsync(role.RoleCode, cancellationToken))
            return UserGroupOperationResult.Fail(SystemAccountGuard.ProtectedGroupMessage);

        if (!SetOriginalRowVersion(role, input.RowVersion, out var rowVersionError))
            return rowVersionError!;

        Normalize(input);

        // Name, description and active status are editable by both roles.
        // Code never changes after creation. The cross-company flag is structural.
        var errors = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(input.GroupName) || input.GroupName.Length > UserGroupSetupConstants.NameMaxLength)
            errors[nameof(input.GroupName)] = Loc.T("Name is required and must be {0} characters or fewer.", UserGroupSetupConstants.NameMaxLength);
        if (input.Description is { Length: > UserGroupSetupConstants.DescriptionMaxLength })
            errors[nameof(input.Description)] = Loc.T("Description must be {0} characters or fewer.", UserGroupSetupConstants.DescriptionMaxLength);
        if (errors.Count > 0) return UserGroupOperationResult.FieldFail(errors);

        if (!input.IsActive && role.IsActive && await _lockoutGuard.WouldGroupActionRemoveLastEligibleAdminAsync(role.Id, cancellationToken))
        {
            return UserGroupOperationResult.Fail(
                Loc.T("Cannot deactivate this user group because it contains the only active administrator(s) with Access Right Setup rights in the system."));
        }

        var before = Snapshot(role);

        role.RoleName = input.GroupName;
        role.Description = input.Description;
        role.IsActive = input.IsActive;
        role.UpdatedAt = DateTimeOffset.UtcNow;
        role.UpdatedBy = userId;

        audit.Record(EntityType, AuditAction.Update, role.Id,
            $"Updated user group '{role.RoleName}' ({role.RoleCode}).",
            new { before, after = Snapshot(role) });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return UserGroupOperationResult.Conflict();
        }

        return UserGroupOperationResult.Ok(role.Id, Loc.T("{0} was saved.", role.RoleName));
    }

    public Task<UserGroupOperationResult> SetActiveAsync(long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => SetActiveCoreAsync(id, isActive, rowVersion, userId, ct), r => r.Succeeded, cancellationToken);

    private async Task<UserGroupOperationResult> SetActiveCoreAsync(
        long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, cancellationToken);
        if (role is null) return UserGroupOperationResult.Fail(Loc.T("This user group no longer exists."));
        if (await IsProtectedFromActorAsync(role.RoleCode, cancellationToken))
            return UserGroupOperationResult.Fail(SystemAccountGuard.ProtectedGroupMessage);

        if (!SetOriginalRowVersion(role, rowVersion, out var rowVersionError))
            return rowVersionError!;

        if (role.IsActive == isActive)
            return UserGroupOperationResult.Ok(role.Id, Loc.T("No change."));

        if (!isActive && await _lockoutGuard.WouldGroupActionRemoveLastEligibleAdminAsync(role.Id, cancellationToken))
        {
            return UserGroupOperationResult.Fail(
                Loc.T("Cannot deactivate this user group because it contains the only active administrator(s) with Access Right Setup rights in the system."));
        }

        role.IsActive = isActive;
        role.UpdatedAt = DateTimeOffset.UtcNow;
        role.UpdatedBy = userId;

        audit.Record(EntityType, AuditAction.Update, role.Id,
            $"{(isActive ? "Activated" : "Deactivated")} user group '{role.RoleName}' ({role.RoleCode}).",
            new { groupId = role.Id, isActive });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return UserGroupOperationResult.Conflict();
        }

        return UserGroupOperationResult.Ok(
            role.Id, $"{role.RoleName} is now {(isActive ? "active" : "inactive")}.");
    }

    public Task<UserGroupOperationResult> DeleteAsync(long id, string? rowVersion, long? userId, bool canEditStructure, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => DeleteCoreAsync(id, rowVersion, userId, canEditStructure, ct), r => r.Succeeded, cancellationToken);

    private async Task<UserGroupOperationResult> DeleteCoreAsync(
        long id, string? rowVersion, long? userId, bool canEditStructure, CancellationToken cancellationToken = default)
    {
        if (!canEditStructure)
            return UserGroupOperationResult.Fail(Loc.T("You do not have permission to delete user groups."));

        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id && r.DeletedAt == null, cancellationToken);
        if (role is null) return UserGroupOperationResult.Fail(Loc.T("This user group no longer exists."));
        if (await IsProtectedFromActorAsync(role.RoleCode, cancellationToken))
            return UserGroupOperationResult.Fail(SystemAccountGuard.ProtectedGroupMessage);

        if (role.IsSystemRole)
            return UserGroupOperationResult.Fail(
                Loc.T("Built-in user groups cannot be deleted. Deactivate it instead."));
        if (db.CompanyAuthorizationEnabled && (await db.UserRoles.IgnoreQueryFilters().AnyAsync(r => r.RoleId == id, cancellationToken)
            || await db.PlatformUserRoles.AnyAsync(r => r.RoleId == id, cancellationToken)))
            return UserGroupOperationResult.Fail(Loc.T("This global group still has company or platform memberships. Review all scopes before deleting it."));

        if (await _lockoutGuard.WouldGroupActionRemoveLastEligibleAdminAsync(id, cancellationToken))
        {
            return UserGroupOperationResult.Fail(
                Loc.T("Cannot delete this user group because it contains the only active administrator(s) with Access Right Setup rights in the system."));
        }

        // Use exactly the member set the page shows (CompanyUserIds), so a group the
        // admin sees with 0 members can actually be deleted. Memberships the page
        // cannot show - technical accounts without an employee record, users of
        // another company, deleted users - stop working once the group is deleted
        // (membership lookups ignore deleted groups) and are recorded in the audit.
        var companyUserIds = CompanyUserIds(companyContext.CompanyId);
        var assigned = await db.UserRoles.CountAsync(
            ur => ur.RoleId == id && companyUserIds.Contains(ur.UserId), cancellationToken);
        if (assigned > 0)
            return UserGroupOperationResult.Fail(
                assigned == 1 ? Loc.T("{0} user is still assigned to this group. Remove them first, or deactivate the group instead.", assigned) : Loc.T("{0} users are still assigned to this group. Remove them first, or deactivate the group instead.", assigned));
        var hiddenMemberships = await db.UserRoles.CountAsync(
            ur => ur.RoleId == id && !companyUserIds.Contains(ur.UserId), cancellationToken);

        if (!SetOriginalRowVersion(role, rowVersion, out var rowVersionError))
            return rowVersionError!;

        return await ExecuteInTransactionAsync(async ct =>
        {
            // Soft delete, consistent with the rest of the schema.
            role.DeletedAt = DateTimeOffset.UtcNow;
            role.IsActive = false;
            role.UpdatedAt = DateTimeOffset.UtcNow;
            role.UpdatedBy = userId;

            var permissionRows = await db.RoleModulePermissions
                .CountAsync(p => p.RoleId == id, ct);

            audit.Record(EntityType, AuditAction.Delete, role.Id,
                $"Deleted user group '{role.RoleName}' ({role.RoleCode}).",
                new { before = Snapshot(role), orphanedPermissionRows = permissionRows, hiddenMemberships });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return UserGroupOperationResult.Conflict();
            }

            return UserGroupOperationResult.Ok(role.Id, Loc.T("{0} was deleted.", role.RoleName));
        }, cancellationToken);
    }

    // ---------------------------------------------------------------- members

    public async Task<IReadOnlyList<GroupMember>> GetMembersAsync(
        long groupId, CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var companyUserIds = db.EligibleCompanyUsers(companyId)
            .Select(user => user.Id);
        // Number of groups each user belongs to, so the UI can warn when it is
        // about to remove someone's only group.
        var groupCounts = await db.UserRoles.AsNoTracking()
            .Where(ur => companyUserIds.Contains(ur.UserId))
            .GroupBy(ur => ur.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        // Loaded as flat lists and composed in memory: chained GroupJoins do not
        // translate to SQL, and these lookup sets are small.
        var assignments = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.RoleId == groupId && companyUserIds.Contains(ur.UserId))
            .Select(ur => new { ur.UserId, ur.IsPrimary, ur.ValidFrom, ur.ValidUntil })
            .ToListAsync(cancellationToken);
        if (assignments.Count == 0) return [];

        var memberUserIds = assignments.Select(a => a.UserId).ToList();

        var users = await db.Users.AsNoTracking()
            .Where(u => memberUserIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email, u.EmployeeId })
            .ToListAsync(cancellationToken);
        var userById = users.ToDictionary(u => u.Id);

        var employeeIds = users.Where(u => u.EmployeeId.HasValue).Select(u => u.EmployeeId!.Value).ToList();
        var employees = await db.Employees.AsNoTracking()
            .Where(e => employeeIds.Contains(e.Id) && e.DeletedAt == null)
            .Select(e => new { e.Id, e.FullName, e.EmployeeNo, e.PositionId, e.DepartmentId })
            .ToListAsync(cancellationToken);
        var employeeById = employees.ToDictionary(e => e.Id);

        var positionById = await db.Positions.AsNoTracking()
            .Where(p => employees.Select(e => e.PositionId).Contains(p.Id))
            .Select(p => new { p.Id, p.PositionTitle })
            .ToDictionaryAsync(p => p.Id, p => p.PositionTitle, cancellationToken);

        var departmentById = await db.Departments.AsNoTracking()
            .Where(d => employees.Select(e => e.DepartmentId).Contains(d.Id))
            .Select(d => new { d.Id, d.DepartmentName })
            .ToDictionaryAsync(d => d.Id, d => d.DepartmentName, cancellationToken);

        var result = new List<GroupMember>();
        foreach (var a in assignments)
        {
            if (!userById.TryGetValue(a.UserId, out var user)) continue;

            var emp = user.EmployeeId.HasValue && employeeById.TryGetValue(user.EmployeeId.Value, out var e)
                ? e
                : null;

            result.Add(new GroupMember
            {
                UserId = user.Id,
                Email = user.Email,
                EmployeeId = emp?.Id,
                FullName = emp?.FullName,
                EmployeeNo = emp?.EmployeeNo,
                PositionTitle = emp is not null && positionById.TryGetValue(emp.PositionId, out var title) ? title : null,
                Department = emp is not null && departmentById.TryGetValue(emp.DepartmentId, out var dept) ? dept : null,
                IsPrimary = a.IsPrimary,
                ValidFrom = a.ValidFrom,
                ValidUntil = a.ValidUntil,
                IsOnlyGroup = groupCounts.TryGetValue(user.Id, out var c) && c <= 1
            });
        }

        return result.OrderBy(m => m.FullName ?? m.Email).ToList();
    }

    public async Task<IReadOnlyList<PositionCandidateGroup>> GetCandidatesByPositionAsync(
        long groupId, string? search, long? positionId, CancellationToken cancellationToken = default)
    {
        var term = search?.Trim();
        var companyId = companyContext.CompanyId;

        var eligibleEmployees = db.EligibleCompanyUsers(companyId).Select(u => u.EmployeeId);
        var employeeQuery = db.Employees.AsNoTracking()
            .Where(e => e.DeletedAt == null && e.IsActive
                && (db.CompanyAuthorizationEnabled ? eligibleEmployees.Contains(e.Id) : companyId == null || e.CompanyId == companyId));
        if (positionId is { } pid)
        {
            employeeQuery = employeeQuery.Where(e => e.PositionId == pid);
        }

        // Loaded as flat lists and composed in memory: chained GroupJoins do not
        // translate to SQL, and these lookup sets are small.
        var employeeRows = await employeeQuery
            .Select(e => new
            {
                e.Id, e.FullName, e.EmployeeNo, e.PositionId, e.DepartmentId, e.JobGradeId, e.CompanyId
            })
            .ToListAsync(cancellationToken);
        if (employeeRows.Count == 0) return [];

        var employeeIds = employeeRows.Select(e => e.Id).ToList();

        // Left join equivalent: employees without a login simply have no entry.
        var userByEmployeeId = await db.Users.AsNoTracking()
            .Where(u => u.DeletedAt == null && u.EmployeeId != null && employeeIds.Contains(u.EmployeeId!.Value))
            .Select(u => new { u.Id, u.Email, EmployeeId = u.EmployeeId!.Value })
            .ToDictionaryAsync(u => u.EmployeeId, cancellationToken);

        var positionById = await db.Positions.AsNoTracking()
            .Where(p => employeeRows.Select(e => e.PositionId).Contains(p.Id))
            .Select(p => new { p.Id, p.PositionTitle, p.PositionCode })
            .ToDictionaryAsync(p => p.Id, cancellationToken);

        var departmentById = await db.Departments.AsNoTracking()
            .Where(d => employeeRows.Select(e => e.DepartmentId).Contains(d.Id))
            .Select(d => new { d.Id, d.DepartmentName })
            .ToDictionaryAsync(d => d.Id, d => d.DepartmentName, cancellationToken);

        var gradeById = await db.JobGrades.AsNoTracking()
            .Where(g => employeeRows.Select(e => e.JobGradeId).Contains(g.Id))
            .Select(g => new { g.Id, g.GradeCode })
            .ToDictionaryAsync(g => g.Id, g => g.GradeCode, cancellationToken);

        var companyById = await db.Companies.AsNoTracking()
            .Where(c => employeeRows.Select(e => e.CompanyId).Contains(c.Id))
            .Select(c => new { c.Id, c.CompanyCode })
            .ToDictionaryAsync(c => c.Id, c => c.CompanyCode, cancellationToken);

        var raw = employeeRows
            .Select(e => new
            {
                e,
                user = userByEmployeeId.TryGetValue(e.Id, out var u) ? u : null,
                pos = positionById.TryGetValue(e.PositionId, out var p) ? p : null,
                dep = departmentById.TryGetValue(e.DepartmentId, out var d) ? d : null,
                grade = gradeById.TryGetValue(e.JobGradeId, out var g) ? g : null,
                comp = companyById.TryGetValue(e.CompanyId, out var c) ? c : null
            })
            .Where(x => x.pos is not null)
            .ToList();

        if (!string.IsNullOrWhiteSpace(term))
        {
            raw = raw.Where(x =>
                    (x.e.FullName ?? string.Empty).Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (x.e.EmployeeNo ?? string.Empty).Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (x.user != null && x.user.Email.Contains(term, StringComparison.OrdinalIgnoreCase))
                    || x.pos!.PositionTitle.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // Existing membership and each user's other groups, for the badges.
        var userIds = raw.Where(x => x.user != null).Select(x => x.user!.Id).Distinct().ToList();

        var membership = await db.UserRoles.AsNoTracking()
            .Where(ur => userIds.Contains(ur.UserId))
            .Join(db.Roles.AsNoTracking(), ur => ur.RoleId, r => r.Id,
                (ur, r) => new { ur.UserId, ur.RoleId, r.RoleName })
            .ToListAsync(cancellationToken);

        var alreadyInGroup = membership
            .Where(m => m.RoleId == groupId)
            .Select(m => m.UserId)
            .ToHashSet();

        var otherGroups = membership
            .Where(m => m.RoleId != groupId)
            .GroupBy(m => m.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.RoleName).OrderBy(x => x).ToList());

        return raw
            .GroupBy(x => new
            {
                x.pos!.Id,
                x.pos!.PositionTitle,
                x.pos!.PositionCode,
                Department = x.dep ?? string.Empty,
                Company = x.comp ?? string.Empty
            })
            .Select(g => new PositionCandidateGroup
            {
                PositionId = g.Key.Id,
                PositionTitle = g.Key.PositionTitle,
                PositionCode = g.Key.PositionCode,
                Department = g.Key.Department,
                Company = g.Key.Company,
                Candidates = g
                    .Select(x => new MemberCandidate
                    {
                        EmployeeId = x.e.Id,
                        EmployeeNo = x.e.EmployeeNo ?? string.Empty,
                        FullName = x.e.FullName ?? string.Empty,
                        JobGrade = x.grade ?? string.Empty,
                        Department = x.dep ?? string.Empty,
                        Company = x.comp ?? string.Empty,
                        UserId = x.user?.Id,
                        Email = x.user?.Email,
                        IsAlreadyMember = x.user != null && alreadyInGroup.Contains(x.user.Id),
                        CurrentGroups = x.user != null && otherGroups.TryGetValue(x.user.Id, out var gs)
                            ? gs
                            : []
                    })
                    .OrderBy(c => c.FullName)
                    .ToList()
            })
            .OrderBy(p => p.Company)
            .ThenBy(p => p.Department)
            .ThenBy(p => p.PositionTitle)
            .ToList();
    }

    public Task<MemberAssignResult> AddMembersAsync(long groupId, IReadOnlyList<long> userIds, MemberAssignMode mode, long? actingUserId, bool canManage, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => AddMembersCoreAsync(groupId, userIds, mode, actingUserId, canManage, ct), r => r.Succeeded, cancellationToken);

    private async Task<MemberAssignResult> AddMembersCoreAsync(
        long groupId, IReadOnlyList<long> userIds, MemberAssignMode mode,
        long? actingUserId, bool canManage, CancellationToken cancellationToken = default)
    {
        if (!canManage)
            return MemberAssignResult.Fail(Loc.T("You do not have permission to change group members."));

        if (userIds.Count == 0)
            return MemberAssignResult.Fail(Loc.T("Select at least one employee to add."));

        var group = await db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == groupId && r.DeletedAt == null, cancellationToken);
        if (group is null)
            return MemberAssignResult.Fail(Loc.T("This user group no longer exists."));
        var actorIsSystemAccount = await systemAccounts.ActorIsSystemAccountAsync(cancellationToken);
        if (!actorIsSystemAccount && systemAccounts.IsSystemRoleCode(group.RoleCode))
            return MemberAssignResult.Fail(SystemAccountGuard.ProtectedGroupMessage);

        var distinctIds = userIds.Distinct().ToList();
        if (db.CompanyAuthorizationEnabled)
        {
            if (grantPolicy == null) return MemberAssignResult.Fail(Loc.T("Membership authorization is unavailable."));
            try { await grantPolicy.RequireMembershipGrantableAsync(groupId, cancellationToken); }
            catch (EmployeeRuleException ex) { return MemberAssignResult.Fail(ex.Message); }
        }
        var companyId = companyContext.CompanyId;

        var validUsers = await db.EligibleCompanyUsers(companyId)
            .Where(u => distinctIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(cancellationToken);

        var existing = await db.UserRoles.AsNoTracking()
            .Where(ur => distinctIds.Contains(ur.UserId))
            .Select(ur => new { ur.UserId, ur.RoleId })
            .ToListAsync(cancellationToken);

        var alreadyMembers = existing.Where(e => e.RoleId == groupId).Select(e => e.UserId).ToHashSet();
        var skipped = new List<string>();

        foreach (var missing in distinctIds.Where(id => validUsers.All(u => u.Id != id)))
        {
            skipped.Add(Loc.T("user {0}: no login account found", missing));
        }
        foreach (var dupe in validUsers.Where(u => alreadyMembers.Contains(u.Id)))
        {
            skipped.Add(Loc.T("{0}: already a member", dupe.Email));
        }

        // A person holding a system-account group can only be changed by a system account.
        var protectedUsers = actorIsSystemAccount
            ? new HashSet<long>()
            : await systemAccounts.SystemAccountUserIdsAsync(validUsers.Select(u => u.Id).ToList(), cancellationToken);
        foreach (var locked in validUsers.Where(u => protectedUsers.Contains(u.Id) && !alreadyMembers.Contains(u.Id)))
        {
            skipped.Add(Loc.T("{0}: system account, only a system account can change it", locked.Email));
        }

        var toAdd = validUsers.Where(u => !alreadyMembers.Contains(u.Id) && !protectedUsers.Contains(u.Id)).ToList();
        if (toAdd.Count == 0)
        {
            return MemberAssignResult.Ok(0, skipped.Count, skipped,
                Loc.T("Nothing to add. Everyone selected is already a member."));
        }

        var result = await ExecuteInTransactionAsync(async ct =>
        {
            var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
                : await companyTime.GetTodayAsync(ct);

            foreach (var user in toAdd)
            {
                var otherRoleIds = existing
                    .Where(e => e.UserId == user.Id && e.RoleId != groupId)
                    .Select(e => e.RoleId)
                    .ToList();

                if (mode == MemberAssignMode.Replace && otherRoleIds.Count > 0)
                {
                    if (await _lockoutGuard.WouldRemoveLastEligibleAdminAsync(user.Id, null, ct))
                    {
                        return UserGroupOperationResult.Fail(
                            Loc.T("Cannot move {0}. This user is the last active administrator with Access Right Setup management rights in the system.", user.Email));
                    }

                    var rowsToRemove = await db.UserRoles
                        .Where(ur => ur.UserId == user.Id && ur.RoleId != groupId)
                        .ToListAsync(ct);
                    db.UserRoles.RemoveRange(rowsToRemove);
                }

                // Id is left unset: dbo.user_roles has a DB default
                // (DF_user_roles_id = NEXT VALUE FOR seq_user_roles).
                db.UserRoles.Add(new UserRole
                {
                    UserId = user.Id,
                    RoleId = groupId,
                    // Becomes their primary group when it is their only one, or
                    // when Replace removed the others.
                    IsPrimary = mode == MemberAssignMode.Replace || otherRoleIds.Count == 0,
                    ValidFrom = today
                });

                audit.Record(EntityType, AuditAction.Update, groupId,
                    $"Added {user.Email} to user group '{group.RoleName}' ({group.RoleCode}).",
                    new
                    {
                        action = "AddMember",
                        groupId,
                        groupCode = group.RoleCode,
                        userId = user.Id,
                        email = user.Email,
                        mode = mode.ToString(),
                        removedOtherGroupIds = mode == MemberAssignMode.Replace ? otherRoleIds : []
                    });
            }

            await db.SaveChangesAsync(ct);
            return UserGroupOperationResult.Ok(groupId, "members added");
        }, cancellationToken);

        if (!result.Succeeded)
            return MemberAssignResult.Fail(result.Message ?? Loc.T("Could not add members."));

        var message = (mode == MemberAssignMode.Replace
                ? toAdd.Count == 1 ? Loc.T("{0} member moved to {1}.", toAdd.Count, group.RoleName) : Loc.T("{0} members moved to {1}.", toAdd.Count, group.RoleName)
                : toAdd.Count == 1 ? Loc.T("{0} member added to {1}.", toAdd.Count, group.RoleName) : Loc.T("{0} members added to {1}.", toAdd.Count, group.RoleName))
            + (skipped.Count > 0 ? " " + Loc.T("{0} skipped.", skipped.Count) : string.Empty);

        return MemberAssignResult.Ok(toAdd.Count, skipped.Count, skipped, message);
    }

    public Task<UserGroupOperationResult> RemoveMemberAsync(long groupId, long userId, long? actingUserId, bool canManage, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => RemoveMemberCoreAsync(groupId, userId, actingUserId, canManage, ct), r => r.Succeeded, cancellationToken);

    private async Task<UserGroupOperationResult> RemoveMemberCoreAsync(
        long groupId, long userId, long? actingUserId, bool canManage, CancellationToken cancellationToken = default)
    {
        if (!canManage)
            return UserGroupOperationResult.Fail(Loc.T("You do not have permission to change group members."));

        // Safety rail: do not let an administrator remove their own access.
        if (actingUserId is { } acting && acting == userId)
            return UserGroupOperationResult.Fail(
                Loc.T("You cannot remove yourself from a user group. Ask another administrator to do it."));

        var group = await db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == groupId && r.DeletedAt == null, cancellationToken);
        if (group is null)
            return UserGroupOperationResult.Fail(Loc.T("This user group no longer exists."));
        if (!await systemAccounts.ActorIsSystemAccountAsync(cancellationToken))
        {
            if (systemAccounts.IsSystemRoleCode(group.RoleCode))
                return UserGroupOperationResult.Fail(SystemAccountGuard.ProtectedGroupMessage);
            if ((await systemAccounts.SystemAccountUserIdsAsync([userId], cancellationToken)).Count > 0)
                return UserGroupOperationResult.Fail(SystemAccountGuard.ProtectedAccountMessage);
        }

        var companyId = companyContext.CompanyId;
        var belongsToCompany = await db.EligibleCompanyUsers(companyId).AnyAsync(user => user.Id == userId, cancellationToken);
        if (!belongsToCompany)
            return UserGroupOperationResult.Fail(Loc.T("That user is not part of the active company workspace."));

        var row = await db.UserRoles
            .FirstOrDefaultAsync(ur => ur.RoleId == groupId && ur.UserId == userId, cancellationToken);
        if (row is null)
            return UserGroupOperationResult.Fail(Loc.T("That user is not a member of this group."));

        var email = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken) ?? $"user {userId}";

        if (await _lockoutGuard.WouldRemoveLastEligibleAdminAsync(userId, groupId, cancellationToken))
        {
            return UserGroupOperationResult.Fail(
                Loc.T("Cannot remove this member. This is the last active administrator with Access Right Setup management rights in the system. Assign another administrator first."));
        }

        return await ExecuteInTransactionAsync(async ct =>
        {
            db.UserRoles.Remove(row);

            audit.Record(EntityType, AuditAction.Update, groupId,
                $"Removed {email} from user group '{group.RoleName}' ({group.RoleCode}).",
                new
                {
                    action = "RemoveMember",
                    groupId,
                    groupCode = group.RoleCode,
                    userId,
                    email,
                    wasPrimary = row.IsPrimary
                });

            await db.SaveChangesAsync(ct);
            return UserGroupOperationResult.Ok(groupId, Loc.T("{0} was removed from {1}.", email, group.RoleName));
        }, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private static void Normalize(UserGroupSaveInput input)
    {
        input.GroupName = input.GroupName?.Trim() ?? string.Empty;
        input.GroupCode = input.GroupCode?.Trim().ToUpperInvariant() ?? string.Empty;
        input.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
    }

    private async Task<Dictionary<string, string>> ValidateAsync(
        UserGroupSaveInput input, bool isNew, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();

        if (string.IsNullOrWhiteSpace(input.GroupName) || input.GroupName.Length > UserGroupSetupConstants.NameMaxLength)
            errors[nameof(input.GroupName)] = Loc.T("Name is required and must be {0} characters or fewer.", UserGroupSetupConstants.NameMaxLength);

        if (!CodeRegex().IsMatch(input.GroupCode))
        {
            errors[nameof(input.GroupCode)] =
                Loc.T("Code must be {0}-{1} characters: start with a letter, then uppercase letters, digits or underscores.", UserGroupSetupConstants.CodeMinLength, UserGroupSetupConstants.CodeMaxLength);
        }
        else if (isNew && await db.Roles.AnyAsync(r => r.RoleCode == input.GroupCode, cancellationToken))
        {
            // Uniqueness includes soft-deleted rows, because permissions and later
            // code may still reference the code.
            errors[nameof(input.GroupCode)] = Loc.T("This code is already in use.");
        }

        if (input.Description is { Length: > UserGroupSetupConstants.DescriptionMaxLength })
            errors[nameof(input.Description)] = Loc.T("Description must be {0} characters or fewer.", UserGroupSetupConstants.DescriptionMaxLength);

        return errors;
    }

    /// <summary>
    /// Users counted as group members on this page: live accounts linked to a live
    /// employee of the active company (any company when no company is active).
    /// </summary>
    private IQueryable<long> CompanyUserIds(long? companyId) =>
        db.EligibleCompanyUsers(companyId)
            .Select(user => user.Id);

    private bool SetOriginalRowVersion(Role role, string? rowVersion, out UserGroupOperationResult? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(rowVersion)) return true;
        try
        {
            db.Entry(role).Property(x => x.RowVersion).OriginalValue = Convert.FromBase64String(rowVersion);
            return true;
        }
        catch (FormatException)
        {
            error = UserGroupOperationResult.Conflict();
            return false;
        }
    }

    private static object Snapshot(Role role) => new
    {
        role.RoleCode,
        role.RoleName,
        role.Description,
        role.IsActive,
        role.IsSystemRole
    };

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };
}
