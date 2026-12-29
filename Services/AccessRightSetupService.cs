using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services.Localization;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IAccessRightSetupService
{
    /// <summary>The user groups that can be edited, for the selector.</summary>
    Task<IReadOnlyList<UserGroupListItem>> GetGroupsAsync(CancellationToken cancellationToken = default);

    /// <summary>The full module matrix for one group, with current rights applied.</summary>
    Task<AccessRightMatrix?> GetMatrixAsync(long groupId, CancellationToken cancellationToken = default);

    Task<AccessRightSaveResult> SaveAsync(
        long groupId, IReadOnlyList<AccessRightPostedRow> rows,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default);

    /// <summary>Copies every right from one group to another, replacing the target's rights.</summary>
    Task<AccessRightSaveResult> CopyFromAsync(
        long targetGroupId, long sourceGroupId,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default);
}

/// <summary>
/// Edits dbo.role_module_permissions: which modules a user group may see and what
/// it may do on each. A module's supports_* flags cap what can be granted, and
/// is_sensitive gates can_view_sensitive.
/// </summary>
public sealed class AccessRightSetupService(
    HrmsDbContext db,
    IHrmsAuditWriter audit,
    INavigationCacheSignal navigationCache,
    ICurrentCompanyContext companyContext,
    IAdminLockoutGuard? lockoutGuard = null) : IAccessRightSetupService
{
    private const string EntityType = "AccessRight";
    private string ManagementCode => db.CompanyAuthorizationEnabled && !db.PlatformPermissionEditor ? "COMPANY_ACCESS_RIGHT_SETUP" : "ACCESS_RIGHT_SETUP";
    private long? ManagementCompanyId => db.CompanyAuthorizationEnabled && !db.PlatformPermissionEditor ? companyContext.CompanyId : null;
    private readonly IAdminLockoutGuard _lockoutGuard = lockoutGuard ?? new AdminLockoutGuard(db);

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

    public async Task<IReadOnlyList<UserGroupListItem>> GetGroupsAsync(
        CancellationToken cancellationToken = default)
    {
        var companyId = companyContext.CompanyId;
        var (systemModuleIds, companyModuleIds) =
            await ModuleCatalogPolicy.LoadConfigurableModuleIdsAsync(db, cancellationToken);
        if (db.CompanyAuthorizationEnabled)
        {
            if (db.PlatformPermissionEditor) companyModuleIds = [];
            else systemModuleIds = [];
        }
        var companyUserIds = db.EligibleCompanyUsers(companyId)
            .Select(user => user.Id);
        var members = db.UserRoles.Where(ur => companyUserIds.Contains(ur.UserId)).Select(ur => new { ur.RoleId, ur.UserId });
        if (db.CompanyAuthorizationEnabled && db.PlatformPermissionEditor)
            members = db.PlatformUserRoles.Where(ur => ur.User.DeletedAt == null).Select(ur => new { ur.RoleId, ur.UserId });

        return await db.Roles.AsNoTracking()
            .Where(r => r.DeletedAt == null)
            .OrderBy(r => r.RoleName)
            .Select(r => new UserGroupListItem
            {
                Id = r.Id,
                GroupCode = r.RoleCode,
                GroupName = r.RoleName,
                Description = r.Description,
                IsSystem = r.IsSystemRole,
                IsActive = r.IsActive,
                AssignedUserCount = members.Count(ur => ur.RoleId == r.Id),
                ModuleCount = db.RoleModulePermissions.Count(p => p.RoleId == r.Id && p.CanView
                    && ((p.CompanyId == null && systemModuleIds.Contains(p.ModuleId))
                        || (companyId != null && p.CompanyId == companyId && companyModuleIds.Contains(p.ModuleId)))),
                CreatedAt = r.CreatedAt,
                UpdatedAt = r.UpdatedAt,
                RowVersion = Convert.ToBase64String(r.RowVersion)
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<AccessRightMatrix?> GetMatrixAsync(
        long groupId, CancellationToken cancellationToken = default)
    {
        var group = await db.Roles.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == groupId && r.DeletedAt == null, cancellationToken);
        if (group is null) return null;

        var allModules = await db.Modules.AsNoTracking()
            .Where(m => m.DeletedAt == null)
            .Select(m => new
            {
                m.Id, m.ModuleCode, m.ModuleName, m.ParentModuleId, m.ModuleType, m.RouteSlug,
                m.SortOrder, m.IsActive, m.WorkspaceScope, m.DataScope, m.SupportsCreate, m.SupportsEdit, m.SupportsDelete,
                m.SupportsApprove, m.SupportsExport, m.IsSensitive
            })
            .ToListAsync(cancellationToken);
        allModules.RemoveAll(module => !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode, db.CompanyAuthorizationEnabled));

        var structuralContainerIds = new HashSet<long>();
        var modules = allModules;
        if (db.CompanyAuthorizationEnabled)
        {
            var targetScope = db.PlatformPermissionEditor
                ? ModuleSetupConstants.ScopeSystem
                : ModuleSetupConstants.ScopeCompany;
            var byId = allModules.ToDictionary(m => m.Id);
            var inScopeIds = allModules
                .Where(m => m.WorkspaceScope == targetScope)
                .Select(m => m.Id)
                .ToHashSet();

            // Retain cross-scope ancestor GROUP containers as read-only structural headers so
            // both Company Permissions and Platform Permissions follow the exact Module Setup
            // and left-sidebar hierarchy without ever exposing or modifying out-of-scope grants.
            foreach (var id in inScopeIds)
            {
                var seen = new HashSet<long> { id };
                var parentId = byId[id].ParentModuleId;
                while (parentId is { } pid && seen.Add(pid) && byId.TryGetValue(pid, out var parent))
                {
                    if (!inScopeIds.Contains(pid) && parent.ModuleType == ModuleSetupConstants.TypeGroup)
                    {
                        structuralContainerIds.Add(pid);
                    }
                    parentId = parent.ParentModuleId;
                }
            }

            modules = allModules
                .Where(m => inScopeIds.Contains(m.Id) || structuralContainerIds.Contains(m.Id))
                .ToList();
        }

        var editableModules = modules.Where(m => !structuralContainerIds.Contains(m.Id)).ToList();
        var systemIds = editableModules.Where(module => module.WorkspaceScope == ModuleSetupConstants.ScopeSystem).Select(module => module.Id).ToArray();
        var companyIds = editableModules.Where(module => module.WorkspaceScope == ModuleSetupConstants.ScopeCompany).Select(module => module.Id).ToArray();
        var activeCompanyId = companyContext.RequireCompanyId();
        var existing = await db.RoleModulePermissions.AsNoTracking()
            .Where(p => p.RoleId == groupId
                && ((p.CompanyId == null && systemIds.Contains(p.ModuleId))
                    || (p.CompanyId == activeCompanyId && companyIds.Contains(p.ModuleId))))
            .ToDictionaryAsync(p => p.ModuleId, cancellationToken);

        var allActions = await db.ModuleActions.AsNoTracking()
            .Where(a => a.IsActive && a.DeletedAt == null && a.ActionCode != "parameters.default-password")
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var existingActionGrants = (await db.RoleModuleActionPermissions.AsNoTracking()
            .Where(p => p.RoleId == groupId
                && ((p.CompanyId == null) || (p.CompanyId == activeCompanyId))
                && (!db.CompanyAuthorizationEnabled || p.CompanyId == ManagementCompanyId))
            .ToListAsync(cancellationToken))
            .GroupBy(p => p.ModuleActionId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(p => p.CompanyId.HasValue).First());

        var companyId = companyContext.CompanyId;
        var eligibleUsers = db.EligibleCompanyUsers(companyId).Select(u => u.Id);
        var memberCount = db.CompanyAuthorizationEnabled && db.PlatformPermissionEditor
            ? await db.PlatformUserRoles.CountAsync(ur => ur.RoleId == groupId && ur.User.DeletedAt == null, cancellationToken)
            : await db.UserRoles.CountAsync(ur => ur.RoleId == groupId && eligibleUsers.Contains(ur.UserId), cancellationToken);

        // Detect if this user group is currently the only active group with full access (CanView && CanEdit)
        // to Access Right Setup. If so, its Access Right Setup permissions are locked to prevent lockout.
        var accessRightSetupModule = editableModules.FirstOrDefault(m => m.ModuleCode == ManagementCode);
        var hasSoleAccessRightFullAccess = false;
        if (accessRightSetupModule is not null
            && existing.TryGetValue(accessRightSetupModule.Id, out var currentGrant)
            && currentGrant.CanView && currentGrant.CanEdit)
        {
            var otherActiveGroupsWithFullAccess = await (
                from p in db.RoleModulePermissions.AsNoTracking()
                join r in db.Roles.AsNoTracking() on p.RoleId equals r.Id
                where r.Id != groupId
                   && r.IsActive
                   && r.DeletedAt == null
                   && p.ModuleId == accessRightSetupModule.Id
                   && p.CompanyId == ManagementCompanyId
                   && p.CanView
                   && p.CanEdit
                select r.Id
            ).AnyAsync(cancellationToken);

            hasSoleAccessRightFullAccess = !otherActiveGroupsWithFullAccess;
        }

        // Order the flat list as a depth-first tree so the matrix reads top-down.
        var childrenByParent = modules
            .GroupBy(m => m.ParentModuleId.HasValue && modules.Any(p => p.Id == m.ParentModuleId) ? m.ParentModuleId.Value : 0)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(m => m.ModuleType == ModuleSetupConstants.TypePage ? 0 : 1)
                    .ThenBy(m => m.SortOrder)
                    .ThenBy(m => m.Id)
                    .ToList());

        var rows = new List<AccessRightRow>();

        void Walk(long parentKey, int depth, bool ancestorDisabled = false)
        {
            if (!childrenByParent.TryGetValue(parentKey, out var children)) return;
            foreach (var m in children)
            {
                var isStructuralContainer = structuralContainerIds.Contains(m.Id);
                var flags = !isStructuralContainer && existing.TryGetValue(m.Id, out var p)
                    ? new ModulePermissionFlags
                    {
                        CanView = p.CanView,
                        CanCreate = p.CanCreate,
                        CanEdit = p.CanEdit,
                        CanDelete = p.CanDelete,
                        CanApprove = p.CanApprove,
                        CanExport = p.CanExport,
                        CanViewSensitive = p.CanViewSensitive
                    }
                    : new ModulePermissionFlags();

                var actions = isStructuralContainer
                    ? new List<AccessRightActionItem>()
                    : allActions
                        .Where(a => a.ModuleId == m.Id)
                        .Select(a => new AccessRightActionItem
                        {
                            ActionId = a.Id,
                            ActionCode = a.ActionCode,
                            Label = a.Label,
                            Description = a.Description,
                            IsAllowed = existingActionGrants.TryGetValue(a.Id, out var ap) && ap.IsAllowed
                        })
                        .ToList();

                rows.Add(new AccessRightRow
                {
                    ModuleId = m.Id,
                    ParentModuleId = m.ParentModuleId,
                    ModuleCode = m.ModuleCode,
                    ModuleName = m.ModuleName,
                    ModuleType = m.ModuleType,
                    WorkspaceScope = m.WorkspaceScope,
                    DataScope = m.DataScope,
                    RouteSlug = m.RouteSlug,
                    Depth = depth,
                    IsModuleActive = m.IsActive && !ancestorDisabled,
                    IsDisabledByParent = ancestorDisabled,
                    SupportsCreate = !isStructuralContainer && m.SupportsCreate,
                    SupportsEdit = !isStructuralContainer && m.SupportsEdit,
                    SupportsDelete = !isStructuralContainer && m.SupportsDelete,
                    SupportsApprove = !isStructuralContainer && m.SupportsApprove,
                    SupportsExport = !isStructuralContainer && m.SupportsExport,
                    IsSensitive = !isStructuralContainer && m.IsSensitive,
                    IsLockedSoleFullAccess = !isStructuralContainer && hasSoleAccessRightFullAccess && m.ModuleCode == ManagementCode,
                    IsStructuralContainer = isStructuralContainer,
                    Flags = flags,
                    Actions = actions
                });

                Walk(m.Id, depth + 1, ancestorDisabled || !m.IsActive);
            }
        }

        Walk(0, 0);

        // Workspace containers are organisational, not new permission grants.
        // Reflect existing child access so saving an unchanged matrix cannot
        // clear moved pages merely because a new parent has no saved grant.
        foreach (var row in rows.AsEnumerable().Reverse())
        {
            if (!row.IsStructuralContainer
                && row.ModuleType == ModuleSetupConstants.TypeGroup
                && (row.ModuleCode is "MY_SPACE" or "MY_TEAM"
                    || row.ModuleCode.StartsWith("SPACE_", StringComparison.Ordinal)
                    || row.ModuleCode.StartsWith("TEAM_", StringComparison.Ordinal)))
                row.Flags.CanView = rows.Any(child => child.ParentModuleId == row.ModuleId && child.Flags.CanView);
        }

        return new AccessRightMatrix
        {
            GroupId = group.Id,
            GroupCode = group.RoleCode,
            GroupName = group.RoleName,
            IsGroupActive = group.IsActive,
            IsProtected = AccessRightSetupPermissions.IsProtectedGroup(group.RoleCode),
            HasSoleFullAccessRight = hasSoleAccessRightFullAccess,
            EligibleAdminCount = await _lockoutGuard.GetEligibleAdminCountAsync(cancellationToken),
            MemberCount = memberCount,
            Rows = rows
        };
    }

    // -------------------------------------------------------------- mutations

    public Task<AccessRightSaveResult> SaveAsync(long groupId, IReadOnlyList<AccessRightPostedRow> rows,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => SaveCoreAsync(groupId, rows, actingUserId, canEdit, ct), r => r.Succeeded, cancellationToken);

    private async Task<AccessRightSaveResult> SaveCoreAsync(
        long groupId, IReadOnlyList<AccessRightPostedRow> rows,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default)
    {
        if (!canEdit)
            return AccessRightSaveResult.Fail(Loc.T("You do not have permission to change access rights."));

        var matrix = await GetMatrixAsync(groupId, cancellationToken);
        if (matrix is null)
            return AccessRightSaveResult.Fail(Loc.T("This user group no longer exists."));

        var editableRows = matrix.Rows.Where(r => !r.IsStructuralContainer).ToList();
        var rowByModule = editableRows.ToDictionary(r => r.ModuleId);
        var postedByModule = rows
            .Where(r => rowByModule.ContainsKey(r.ModuleId))
            .GroupBy(r => r.ModuleId)
            .ToDictionary(g => g.Key, g => g.Last());

        var desiredByModule = new Dictionary<long, ModulePermissionFlags>();
        foreach (var (moduleId, row) in rowByModule)
        {
            var desired = postedByModule.TryGetValue(moduleId, out var posted)
                ? new ModulePermissionFlags
                {
                    CanView = posted.CanView,
                    CanCreate = posted.CanCreate,
                    CanEdit = posted.CanEdit,
                    CanDelete = posted.CanDelete,
                    CanApprove = posted.CanApprove,
                    CanExport = posted.CanExport,
                    CanViewSensitive = posted.CanViewSensitive
                }
                : new ModulePermissionFlags();

            desired.Normalize(row);
            desiredByModule[moduleId] = desired;
        }

        // A disabled group disables its entire branch. Rows are depth-first, so
        // clearing a parent naturally clears children, grandchildren and every
        // page beneath it (including through read-only structural containers).
        // This is enforced server-side as well as in the UI.
        var clearedBranches = new HashSet<long>();
        foreach (var row in matrix.Rows)
        {
            var parentCleared = row.ParentModuleId is { } parentId
                && (clearedBranches.Contains(parentId)
                    || (desiredByModule.TryGetValue(parentId, out var parent) && !parent.CanView));

            if (row.IsStructuralContainer)
            {
                if (parentCleared) clearedBranches.Add(row.ModuleId);
                continue;
            }

            if (parentCleared)
            {
                desiredByModule[row.ModuleId] = new ModulePermissionFlags();
                clearedBranches.Add(row.ModuleId);
            }
            else if (!desiredByModule[row.ModuleId].CanView)
            {
                clearedBranches.Add(row.ModuleId);
            }
        }

        var systemIds = editableRows.Where(row => row.WorkspaceScope == ModuleSetupConstants.ScopeSystem).Select(row => row.ModuleId).ToArray();
        var companyIds = editableRows.Where(row => row.WorkspaceScope == ModuleSetupConstants.ScopeCompany).Select(row => row.ModuleId).ToArray();
        var activeCompanyId = companyContext.RequireCompanyId();
        var existing = await db.RoleModulePermissions
            .Where(p => p.RoleId == groupId
                && ((p.CompanyId == null && systemIds.Contains(p.ModuleId))
                    || (p.CompanyId == activeCompanyId && companyIds.Contains(p.ModuleId))))
            .ToDictionaryAsync(p => p.ModuleId, cancellationToken);

        // Prevent administrative lockout: at least one active user group must retain full access (CanView && CanEdit)
        // to Access Right Setup. If this group currently holds full access and no other active group does,
        // it cannot uncheck or lose Access Right Setup full access.
        var accessRightSetupRow = matrix.Rows.FirstOrDefault(r => r.ModuleCode == ManagementCode);
        if (db.CompanyAuthorizationEnabled && accessRightSetupRow != null)
        {
            var desired = desiredByModule.GetValueOrDefault(accessRightSetupRow.ModuleId);
            if (desired == null || !desired.CanView || !desired.CanEdit)
            {
                var admins = await ScopedAdministrationSafety.AdministratorsAsync(db, ManagementCompanyId, cancellationToken);
                if (admins.Count > 0 && !admins.Any(a => a.RoleId != groupId))
                    return AccessRightSaveResult.Fail(Loc.T("Assign another usable administrator in this scope before removing these permissions."));
            }
        }
        if (accessRightSetupRow is not null && accessRightSetupRow.Flags.CanView && accessRightSetupRow.Flags.CanEdit)
        {
            var desiredAccessRight = desiredByModule.GetValueOrDefault(accessRightSetupRow.ModuleId);
            var maintainsFullAccess = desiredAccessRight is not null && desiredAccessRight.CanView && desiredAccessRight.CanEdit;
            if (!maintainsFullAccess)
            {
                var otherGroupHasFullAccess = await (
                    from p in db.RoleModulePermissions.AsNoTracking()
                    join r in db.Roles.AsNoTracking() on p.RoleId equals r.Id
                    where r.Id != groupId
                       && r.IsActive
                       && r.DeletedAt == null
                       && p.ModuleId == accessRightSetupRow.ModuleId
                       && p.CompanyId == ManagementCompanyId
                       && p.CanView
                       && p.CanEdit
                    select r.Id
                ).AnyAsync(cancellationToken);

                if (!otherGroupHasFullAccess)
                {
                    return AccessRightSaveResult.Fail(
                        Loc.T("Cannot remove Access Right Setup from this group. At least one active user group must retain full access (View and Edit) to Access Right Setup to prevent administrative lockout."));
                }
            }
        }

        var changes = new List<string>();
        var permissionChanges = new List<AuditChange>();
        int added = 0, updated = 0, removed = 0;

        foreach (var (moduleId, row) in rowByModule)
        {
            var desired = desiredByModule[moduleId];

            var before = row.Flags;
            existing.TryGetValue(moduleId, out var entity);

            AddPermissionChange("View", entity?.CanView, desired.CanView);
            AddPermissionChange("Create", entity?.CanCreate, desired.CanCreate);
            AddPermissionChange("Edit", entity?.CanEdit, desired.CanEdit);
            AddPermissionChange("Delete", entity?.CanDelete, desired.CanDelete);
            AddPermissionChange("Approve", entity?.CanApprove, desired.CanApprove);
            AddPermissionChange("Export", entity?.CanExport, desired.CanExport);
            AddPermissionChange("View sensitive", entity?.CanViewSensitive, desired.CanViewSensitive);

            void AddPermissionChange(string permission, bool? oldValue, bool newValue)
            {
                if ((oldValue ?? false) == newValue) return;
                permissionChanges.Add(new AuditChange
                {
                    Field = $"{row.ModuleName} ({row.ModuleCode}) · {permission}",
                    OldValue = oldValue ?? false,
                    NewValue = newValue
                });
            }

            if (!desired.GrantsAnything)
            {
                if (entity is not null)
                {
                    db.RoleModulePermissions.Remove(entity);
                    removed++;
                    changes.Add($"{row.ModuleCode}: {before} -> none");
                }
                continue;
            }

            if (entity is null)
            {
                // Id is left unset: the table has a DB default
                // (DF_role_module_permissions_id = NEXT VALUE FOR seq_role_module_permissions).
                db.RoleModulePermissions.Add(new RoleModulePermission
                {
                    CompanyId = row.WorkspaceScope == ModuleSetupConstants.ScopeSystem ? null : activeCompanyId,
                    RoleId = groupId,
                    ModuleId = moduleId,
                    CanView = desired.CanView,
                    CanCreate = desired.CanCreate,
                    CanEdit = desired.CanEdit,
                    CanDelete = desired.CanDelete,
                    CanApprove = desired.CanApprove,
                    CanExport = desired.CanExport,
                    CanViewSensitive = desired.CanViewSensitive
                });
                added++;
                changes.Add($"{row.ModuleCode}: none -> {desired}");
                continue;
            }

            var unchanged =
                entity.CanView == desired.CanView
                && entity.CanCreate == desired.CanCreate
                && entity.CanEdit == desired.CanEdit
                && entity.CanDelete == desired.CanDelete
                && entity.CanApprove == desired.CanApprove
                && entity.CanExport == desired.CanExport
                && entity.CanViewSensitive == desired.CanViewSensitive;
            if (unchanged) continue;

            entity.CanView = desired.CanView;
            entity.CanCreate = desired.CanCreate;
            entity.CanEdit = desired.CanEdit;
            entity.CanDelete = desired.CanDelete;
            entity.CanApprove = desired.CanApprove;
            entity.CanExport = desired.CanExport;
            entity.CanViewSensitive = desired.CanViewSensitive;
            updated++;
            changes.Add($"{row.ModuleCode}: {before} -> {desired}");
        }

        var existingActionGrantsList = await db.RoleModuleActionPermissions
            .Where(p => p.RoleId == groupId
                && ((p.CompanyId == null) || (p.CompanyId == activeCompanyId)))
            .ToListAsync(cancellationToken);

        var allActions = await db.ModuleActions.AsNoTracking()
            .Where(a => a.IsActive && a.DeletedAt == null && a.ActionCode != "parameters.default-password")
            .ToListAsync(cancellationToken);

        foreach (var (moduleId, row) in rowByModule)
        {
            var desired = desiredByModule[moduleId];
            postedByModule.TryGetValue(moduleId, out var posted);
            var postedAllowedActionIds = (posted?.AllowedActionIds ?? []).ToHashSet();
            var moduleActions = allActions.Where(a => a.ModuleId == moduleId).ToList();

            foreach (var action in moduleActions)
            {
                var shouldAllow = desired.CanView && postedAllowedActionIds.Contains(action.Id);
                var targetCompanyId = row.WorkspaceScope == ModuleSetupConstants.ScopeSystem ? null : (long?)activeCompanyId;
                var matchingGrants = existingActionGrantsList.Where(p => p.ModuleActionId == action.Id
                    && (!db.CompanyAuthorizationEnabled || p.CompanyId == targetCompanyId)).ToList();
                var existingGrant = matchingGrants.FirstOrDefault(p => p.CompanyId == targetCompanyId)
                    ?? matchingGrants.FirstOrDefault();

                if (shouldAllow)
                {
                    if (existingGrant is null)
                    {
                        var newGrant = new RoleModuleActionPermission
                        {
                            CompanyId = targetCompanyId,
                            RoleId = groupId,
                            ModuleActionId = action.Id,
                            IsAllowed = true,
                            CreatedAt = DateTimeOffset.UtcNow,
                            CreatedBy = actingUserId
                        };
                        db.RoleModuleActionPermissions.Add(newGrant);
                        existingActionGrantsList.Add(newGrant);
                        added++;
                        changes.Add($"{row.ModuleCode} action {action.ActionCode}: none -> granted");
                        RecordActionChange(null, true);
                    }
                    else if (!existingGrant.IsAllowed)
                    {
                        existingGrant.IsAllowed = true;
                        existingGrant.UpdatedAt = DateTimeOffset.UtcNow;
                        existingGrant.UpdatedBy = actingUserId;
                        updated++;
                        changes.Add($"{row.ModuleCode} action {action.ActionCode}: revoked -> granted");
                        RecordActionChange(false, true);
                    }
                }
                else
                {
                    if (matchingGrants.Count > 0)
                    {
                        foreach (var g in matchingGrants)
                        {
                            RecordActionChange(g.IsAllowed, null);
                            db.RoleModuleActionPermissions.Remove(g);
                            existingActionGrantsList.Remove(g);
                        }
                        removed += matchingGrants.Count;
                        changes.Add($"{row.ModuleCode} action {action.ActionCode}: granted -> none");
                    }
                }

                void RecordActionChange(bool? oldValue, bool? newValue) =>
                    permissionChanges.Add(new AuditChange
                    {
                        Field = $"{row.ModuleName} ({row.ModuleCode}) · {action.ActionCode}",
                        OldValue = oldValue,
                        NewValue = newValue
                    });
            }
        }

        if (added == 0 && updated == 0 && removed == 0)
        {
            return AccessRightSaveResult.Ok(0, 0, 0, [], Loc.T("No changes to save."));
        }

        return await ExecuteInTransactionAsync(async ct =>
        {
            audit.Record(EntityType, AuditAction.Update, groupId,
                $"Updated access rights for user group '{matrix.GroupName}' ({matrix.GroupCode}): "
                + $"{added} added, {updated} changed, {removed} removed.",
                new
                {
                    groupId,
                    companyId = companyContext.CompanyId,
                    groupCode = matrix.GroupCode,
                    groupName = matrix.GroupName,
                    added,
                    updated,
                    removed,
                    permissionChanges = permissionChanges.Take(100).ToList()
                });

            await db.SaveChangesAsync(ct);

            // Drop every cached sidebar so the change is visible on the next request
            // instead of after the cache TTL.
            navigationCache.Invalidate();

            return AccessRightSaveResult.Ok(added, updated, removed, changes,
                Loc.T("Access rights saved for {0}: {1} added, {2} changed, {3} removed.", matrix.GroupName, added, updated, removed));
        }, cancellationToken);
    }

    public Task<AccessRightSaveResult> CopyFromAsync(long targetGroupId, long sourceGroupId,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default) =>
        ScopedAdministrationSafety.ChangeAsync(db, ct => CopyCoreAsync(targetGroupId, sourceGroupId, actingUserId, canEdit, ct), r => r.Succeeded, cancellationToken);

    private async Task<AccessRightSaveResult> CopyCoreAsync(
        long targetGroupId, long sourceGroupId,
        long? actingUserId, bool canEdit, CancellationToken cancellationToken = default)
    {
        if (!canEdit)
            return AccessRightSaveResult.Fail(Loc.T("You do not have permission to change access rights."));
        if (targetGroupId == sourceGroupId)
            return AccessRightSaveResult.Fail(Loc.T("Choose a different group to copy from."));

        var source = await GetMatrixAsync(sourceGroupId, cancellationToken);
        if (source is null) return AccessRightSaveResult.Fail(Loc.T("The group to copy from no longer exists."));

        var posted = source.Rows
            .Where(r => !r.IsStructuralContainer && (r.Flags.GrantsAnything || r.Actions.Any(a => a.IsAllowed)))
            .Select(r => new AccessRightPostedRow
            {
                ModuleId = r.ModuleId,
                CanView = r.Flags.CanView,
                CanCreate = r.Flags.CanCreate,
                CanEdit = r.Flags.CanEdit,
                CanDelete = r.Flags.CanDelete,
                CanApprove = r.Flags.CanApprove,
                CanExport = r.Flags.CanExport,
                CanViewSensitive = r.Flags.CanViewSensitive,
                AllowedActionIds = r.Actions.Where(a => a.IsAllowed).Select(a => a.ActionId).ToList()
            })
            .ToList();

        var result = await SaveAsync(targetGroupId, posted, actingUserId, canEdit, cancellationToken);
        return result.Succeeded
            ? AccessRightSaveResult.Ok(result.AddedRows, result.UpdatedRows, result.RemovedRows,
                result.Changes, Loc.T("Copied access rights from {0}.", source.GroupName))
            : result;
    }
}
