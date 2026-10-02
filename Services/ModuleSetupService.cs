using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IModuleSetupService
{
    Task<IReadOnlyList<ModuleTreeNode>> GetTreeAsync(CancellationToken cancellationToken = default);
    Task<ModuleDetail?> GetAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ModuleParentOption>> GetParentOptionsAsync(long? excludeSubtreeRootId, CancellationToken cancellationToken = default);

    Task<ModuleOperationResult> CreateAsync(ModuleSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> UpdateAsync(ModuleSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> MoveAsync(long id, ModuleMoveDirection direction, long? userId, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> MoveToParentAsync(long id, long? newParentId, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> SetActiveAsync(long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> DeleteAsync(long id, string? rowVersion, long? userId, bool canDelete, CancellationToken cancellationToken = default);
}

public sealed partial class ModuleSetupService(
    HrmsDbContext db,
    IModuleAuditWriter audit,
    INavigationCacheSignal navigationCache) : IModuleSetupService
{
    [GeneratedRegex("^[A-Z][A-Z0-9_]{2,99}$")]
    private static partial Regex CodeRegex();

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugRegex();

    // Runs the given work inside a transaction, compatible with the connection's
    // retrying execution strategy (EnableRetryOnFailure). Directly calling
    // BeginTransactionAsync is not allowed when a retry strategy is configured.
    private async Task<ModuleOperationResult> ExecuteInTransactionAsync(
        Func<CancellationToken, Task<ModuleOperationResult>> work, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work(ct);
            if (result.Succeeded)
            {
                await tx.CommitAsync(ct);
            }
            else
            {
                await tx.RollbackAsync(ct);
            }
            return result;
        }, cancellationToken);
    }

    // ---------------------------------------------------------------- reads

    public async Task<IReadOnlyList<ModuleTreeNode>> GetTreeAsync(CancellationToken cancellationToken = default)
    {
        var modules = await db.Modules.AsNoTracking()
            .Where(m => m.DeletedAt == null)
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.ModuleName)
            .ToListAsync(cancellationToken);
        modules.RemoveAll(module => !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode));

        var nodes = modules.ToDictionary(
            m => m.Id,
            m => new ModuleTreeNode
            {
                Id = m.Id,
                ModuleCode = m.ModuleCode,
                ModuleName = m.ModuleName,
                ParentModuleId = m.ParentModuleId,
                ModuleType = m.ModuleType,
                WorkspaceScope = m.WorkspaceScope,
                DataScope = m.DataScope,
                RouteSlug = m.RouteSlug,
                IconKey = m.IconKey,
                SortOrder = m.SortOrder,
                IsActive = m.IsActive,
                IsSensitive = m.IsSensitive,
                IsSystem = m.IsSystem
            });

        var roots = new List<ModuleTreeNode>();
        foreach (var node in nodes.Values)
        {
            if (node.ParentModuleId is { } parentId && nodes.TryGetValue(parentId, out var parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }

        // Rebuild each root with correct depth and computed hidden state.
        // Match the live sidebar: direct pages are rendered before section groups,
        // then each kind follows its configured sort order.  Using the row id as
        // the final tie-breaker also matches NavigationPermissionService and keeps
        // the order stable when older data contains duplicate sort numbers.
        var ordered = OrderLikeSidebar(roots).ToList();
        var result = new List<ModuleTreeNode>();
        foreach (var root in ordered)
        {
            result.Add(BuildWithDepth(root, 0, false));
        }

        return result;
    }

    private static ModuleTreeNode BuildWithDepth(ModuleTreeNode source, int depth, bool ancestorHidden)
    {
        var node = new ModuleTreeNode
        {
            Id = source.Id,
            ModuleCode = source.ModuleCode,
            ModuleName = source.ModuleName,
            ParentModuleId = source.ParentModuleId,
            ModuleType = source.ModuleType,
            WorkspaceScope = source.WorkspaceScope,
            DataScope = source.DataScope,
            RouteSlug = source.RouteSlug,
            IconKey = source.IconKey,
            SortOrder = source.SortOrder,
            IsActive = source.IsActive,
            IsSensitive = source.IsSensitive,
            IsSystem = source.IsSystem,
            Depth = depth,
            EffectivelyHidden = ancestorHidden
        };

        foreach (var child in OrderLikeSidebar(source.Children))
        {
            node.Children.Add(BuildWithDepth(child, depth + 1, ancestorHidden || !source.IsActive));
        }

        return node;
    }

    private static IOrderedEnumerable<ModuleTreeNode> OrderLikeSidebar(IEnumerable<ModuleTreeNode> nodes) =>
        nodes
            .OrderBy(node => node.ModuleType == ModuleSetupConstants.TypePage ? 0 : 1)
            .ThenBy(node => node.SortOrder)
            .ThenBy(node => node.Id);

    public async Task<ModuleDetail?> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        var module = await db.Modules.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null || !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode)) return null;

        var modules = await db.Modules.AsNoTracking()
            .Where(m => m.DeletedAt == null)
            .ToListAsync(cancellationToken);
        var subtreeIds = CollectSubtreeIds(modules, id);
        var descendantCount = Math.Max(0, subtreeIds.Count - 1);
        var referencingPermissions = await db.RoleModulePermissions
            .CountAsync(p => subtreeIds.Contains(p.ModuleId), cancellationToken);
        var usedByRoles = await db.RoleModulePermissions
            .Where(p => subtreeIds.Contains(p.ModuleId) && p.CanView)
            .Select(p => p.RoleId)
            .Distinct()
            .CountAsync(cancellationToken);

        return new ModuleDetail
        {
            Id = module.Id,
            ModuleCode = module.ModuleCode,
            ModuleName = module.ModuleName,
            ParentModuleId = module.ParentModuleId,
            ModuleType = module.ModuleType,
            WorkspaceScope = module.WorkspaceScope,
            DataScope = module.DataScope,
            RouteSlug = module.RouteSlug,
            IconKey = module.IconKey,
            Description = module.Description,
            SortOrder = module.SortOrder,
            IsActive = module.IsActive,
            IsSensitive = module.IsSensitive,
            IsSystem = module.IsSystem,
            SupportsCreate = module.SupportsCreate,
            SupportsEdit = module.SupportsEdit,
            SupportsDelete = module.SupportsDelete,
            SupportsApprove = module.SupportsApprove,
            SupportsExport = module.SupportsExport,
            IsTopLevel = module.ParentModuleId is null,
            HasChildren = descendantCount > 0,
            DescendantCount = descendantCount,
            UsedByRoleCount = usedByRoles,
            ReferencingPermissionCount = referencingPermissions,
            CreatedAt = module.CreatedAt,
            UpdatedAt = module.UpdatedAt,
            RowVersion = Convert.ToBase64String(module.RowVersion)
        };
    }

    public async Task<IReadOnlyList<ModuleParentOption>> GetParentOptionsAsync(
        long? excludeSubtreeRootId, CancellationToken cancellationToken = default)
    {
        var modules = await db.Modules.AsNoTracking()
            .Where(m => m.DeletedAt == null && m.ModuleType == ModuleSetupConstants.TypeGroup)
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.ModuleName)
            .ToListAsync(cancellationToken);
        modules.RemoveAll(module => !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode));

        // Exclude the moving node's own subtree so a module can't be parented under itself.
        var excluded = excludeSubtreeRootId is { } rootId
            ? CollectSubtreeIds(modules, rootId)
            : [];

        var byId = modules.ToDictionary(m => m.Id);
        var options = new List<ModuleParentOption>();
        foreach (var m in modules)
        {
            if (excluded.Contains(m.Id)) continue;

            var depth = DepthOf(m, byId);
            // A child placed under this parent would sit at depth+1 (1-based); enforce max depth.
            if (depth + 1 >= ModuleSetupConstants.MaxDepth) continue;

            options.Add(new ModuleParentOption(m.Id, BuildLabel(m, byId), depth));
        }

        return options;
    }

    // -------------------------------------------------------------- mutations

    public async Task<ModuleOperationResult> CreateAsync(
        ModuleSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default)
    {
        if (!canEditStructure)
            return ModuleOperationResult.Fail("You do not have permission to create modules.");

        Normalize(input);
        var validation = await ValidateAsync(input, isNew: true, cancellationToken);
        if (validation.Count > 0) return ModuleOperationResult.FieldFail(validation);

        var result = await ExecuteInTransactionAsync(async ct =>
        {
            var siblingCount = await db.Modules
                .CountAsync(m => m.ParentModuleId == input.ParentModuleId && m.DeletedAt == null, ct);

            // Id is left unset: the modules table has a DB default
            // (DF_modules_id = NEXT VALUE FOR seq_modules) and EF maps it as
            // store-generated, so the database assigns it and EF reads it back.
            var isGroup = input.ModuleType == ModuleSetupConstants.TypeGroup;
            var module = new Module
            {
                ModuleCode = input.ModuleCode,
                ModuleName = input.ModuleName,
                ParentModuleId = input.ParentModuleId,
                ModuleType = input.ModuleType,
                WorkspaceScope = input.WorkspaceScope,
                DataScope = input.DataScope,
                RouteSlug = isGroup ? null : input.RouteSlug,
                IconKey = input.ParentModuleId is null && isGroup ? input.IconKey : null,
                Description = input.Description,
                SortOrder = siblingCount + 1,
                IsActive = input.IsActive,
                IsSensitive = !isGroup && input.IsSensitive,
                IsSystem = false,
                SupportsCreate = !isGroup && input.SupportsCreate,
                SupportsEdit = !isGroup && input.SupportsEdit,
                SupportsDelete = !isGroup && input.SupportsDelete,
                SupportsApprove = !isGroup && input.SupportsApprove,
                SupportsExport = !isGroup && input.SupportsExport,
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = userId
            };
            db.Modules.Add(module);

            try
            {
                // Save first so the database assigns module.Id.
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
                return ModuleOperationResult.Fail("That code or slug is already in use. Reload and try again.");
            }

            audit.Record(ModuleAuditAction.Create, module.Id,
                $"Created {module.ModuleType.ToLowerInvariant()} module '{module.ModuleName}' ({module.ModuleCode}).",
                new
                {
                    after = new
                    {
                        module.ModuleCode,
                        module.ModuleName,
                        module.ModuleType,
                        module.RouteSlug,
                        module.ParentModuleId,
                        module.SortOrder
                    }
                });
            await db.SaveChangesAsync(ct);

            return ModuleOperationResult.Ok(module.Id, $"{module.ModuleName} was created.");
        }, cancellationToken);

        if (result.Succeeded) navigationCache.Invalidate();
        return result;
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };

    public async Task<ModuleOperationResult> UpdateAsync(
        ModuleSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default)
    {
        if (input.Id is not { } id)
            return ModuleOperationResult.Fail("The module to update was not specified.");

        var module = await db.Modules.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null) return ModuleOperationResult.Fail("This module no longer exists.");
        if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode)) return HiddenModuleResult();

        if (!SetOriginalRowVersion(module, input.RowVersion, out var rowVersionError))
            return rowVersionError!;

        Normalize(input);

        // Code, slug and type never change after creation. Parent/sensitive/actions
        // are structural (System Developer only). Name/description/icon/active are
        // manageable by both roles.
        var before = Snapshot(module);
        var isGroup = module.ModuleType == ModuleSetupConstants.TypeGroup;

        // Validate the manageable fields for everyone.
        var errors = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(input.ModuleName) || input.ModuleName.Length > 200)
            errors[nameof(input.ModuleName)] = "Name is required and must be 200 characters or fewer.";
        if (input.Description is { Length: > 500 })
            errors[nameof(input.Description)] = "Description must be 500 characters or fewer.";
        if (!isGroup || module.ParentModuleId is not null)
        {
            // icon only meaningful for top-level groups; ignore otherwise (cleared below).
        }
        else if (!string.IsNullOrWhiteSpace(input.IconKey) && !ModuleSetupConstants.IconKeys.Contains(input.IconKey))
        {
            errors[nameof(input.IconKey)] = "Choose a valid icon.";
        }
        if (errors.Count > 0) return ModuleOperationResult.FieldFail(errors);

        module.ModuleName = input.ModuleName;
        module.Description = input.Description;
        module.IsActive = input.IsActive;
        if (canEditStructure)
        {
            module.WorkspaceScope = input.WorkspaceScope;
            module.DataScope = input.DataScope;
        }
        if (isGroup && module.ParentModuleId is null)
        {
            module.IconKey = string.IsNullOrWhiteSpace(input.IconKey) ? null : input.IconKey;
        }

        // Structural fields: only System Developer may change these.
        if (canEditStructure && !isGroup)
        {
            module.IsSensitive = input.IsSensitive;
            module.SupportsCreate = input.SupportsCreate;
            module.SupportsEdit = input.SupportsEdit;
            module.SupportsDelete = input.SupportsDelete;
            module.SupportsApprove = input.SupportsApprove;
            module.SupportsExport = input.SupportsExport;

            // Module capabilities are the upper boundary for every role. If an
            // action is removed here, clear any older grants in the same save so
            // the permission table, Access Right Setup and live page guards stay
            // in sync immediately.
            var grants = await db.RoleModulePermissions
                .Where(permission => permission.ModuleId == module.Id)
                .ToListAsync(cancellationToken);
            foreach (var grant in grants)
            {
                if (!module.SupportsCreate) grant.CanCreate = false;
                if (!module.SupportsEdit) grant.CanEdit = false;
                if (!module.SupportsDelete) grant.CanDelete = false;
                if (!module.SupportsApprove) grant.CanApprove = false;
                if (!module.SupportsExport) grant.CanExport = false;
                if (!module.IsSensitive) grant.CanViewSensitive = false;
            }
        }

        module.UpdatedAt = DateTimeOffset.UtcNow;
        module.UpdatedBy = userId;

        audit.Record(ModuleAuditAction.Update, module.Id,
            $"Updated module '{module.ModuleName}' ({module.ModuleCode}).",
            new { before, after = Snapshot(module) });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ModuleOperationResult.Conflict();
        }

        navigationCache.Invalidate();
        return ModuleOperationResult.Ok(module.Id, $"{module.ModuleName} was saved.");
    }

    public async Task<ModuleOperationResult> MoveAsync(
        long id, ModuleMoveDirection direction, long? userId, CancellationToken cancellationToken = default)
    {
        var module = await db.Modules.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null) return ModuleOperationResult.Fail("This module no longer exists.");
        if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode)) return HiddenModuleResult();

        var result = await ExecuteInTransactionAsync(async ct =>
        {
            var siblings = await db.Modules
                .Where(m => m.ParentModuleId == module.ParentModuleId && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.ModuleName)
                .ToListAsync(ct);

            var index = siblings.FindIndex(m => m.Id == id);
            var target = direction == ModuleMoveDirection.Up ? index - 1 : index + 1;
            if (index < 0 || target < 0 || target >= siblings.Count)
            {
                return ModuleOperationResult.Fail("The module is already at the edge of its group.");
            }

            // Swap the two rows' sort orders directly (avoids transient duplicate values).
            (siblings[index].SortOrder, siblings[target].SortOrder) =
                (siblings[target].SortOrder, siblings[index].SortOrder);
            siblings[index].UpdatedAt = DateTimeOffset.UtcNow;
            siblings[index].UpdatedBy = userId;
            siblings[target].UpdatedAt = DateTimeOffset.UtcNow;
            siblings[target].UpdatedBy = userId;

            audit.Record(ModuleAuditAction.Update, module.Id,
                $"Moved module '{module.ModuleName}' {direction.ToString().ToLowerInvariant()} among its siblings.",
                new { moduleId = module.Id, direction = direction.ToString(), newSortOrder = module.SortOrder });

            await db.SaveChangesAsync(ct);
            return ModuleOperationResult.Ok(module.Id, "Order updated.");
        }, cancellationToken);

        if (result.Succeeded) navigationCache.Invalidate();
        return result;
    }

    public async Task<ModuleOperationResult> MoveToParentAsync(
        long id, long? newParentId, long? userId, bool canEditStructure, CancellationToken cancellationToken = default)
    {
        if (!canEditStructure)
            return ModuleOperationResult.Fail("You do not have permission to move modules between groups.");

        var module = await db.Modules.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null) return ModuleOperationResult.Fail("This module no longer exists.");
        if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode)) return HiddenModuleResult();
        if (module.ParentModuleId == newParentId)
            return ModuleOperationResult.Ok(module.Id, "No change.");

        var all = await db.Modules.AsNoTracking()
            .Where(m => m.DeletedAt == null)
            .ToListAsync(cancellationToken);
        var byId = all.ToDictionary(m => m.Id);

        if (newParentId is { } parentId)
        {
            if (!byId.TryGetValue(parentId, out var parent))
                return ModuleOperationResult.Fail("The selected parent no longer exists.");
            if (!ModuleCatalogPolicy.IsVisibleInSetup(parent.ModuleCode))
                return HiddenModuleResult();
            if (parent.ModuleType != ModuleSetupConstants.TypeGroup)
                return ModuleOperationResult.Fail("A page cannot contain other modules; choose a group as the parent.");

            var subtree = CollectSubtreeIds(all, id);
            if (subtree.Contains(parentId))
                return ModuleOperationResult.Fail("A module cannot be moved beneath itself or one of its descendants.");

            var parentDepth = DepthOf(parent, byId);
            var subtreeDepth = SubtreeHeight(all, id);
            // parentDepth is 0-based; resulting deepest node = parentDepth + 1 + subtreeDepth (0-based) => +1 for 1-based
            if (parentDepth + 1 + subtreeDepth + 1 > ModuleSetupConstants.MaxDepth)
                return ModuleOperationResult.Fail($"That move would exceed the maximum depth of {ModuleSetupConstants.MaxDepth} levels.");
        }

        var result = await ExecuteInTransactionAsync(async ct =>
        {
            var tracked = await db.Modules.FirstAsync(m => m.Id == id, ct);
            var oldParent = tracked.ParentModuleId;

            var destinationCount = await db.Modules
                .CountAsync(m => m.ParentModuleId == newParentId && m.DeletedAt == null && m.Id != id, ct);
            tracked.ParentModuleId = newParentId;
            tracked.SortOrder = destinationCount + 1;
            tracked.UpdatedAt = DateTimeOffset.UtcNow;
            tracked.UpdatedBy = userId;

            // Renumber the old parent's remaining siblings.
            var oldSiblings = await db.Modules
                .Where(m => m.ParentModuleId == oldParent && m.DeletedAt == null && m.Id != id)
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.ModuleName)
                .ToListAsync(ct);
            RenumberSiblings(oldSiblings, userId);

            audit.Record(ModuleAuditAction.Update, tracked.Id,
                $"Moved module '{tracked.ModuleName}' to a new parent group.",
                new { moduleId = tracked.Id, fromParentId = oldParent, toParentId = newParentId });

            await db.SaveChangesAsync(ct);
            return ModuleOperationResult.Ok(tracked.Id, $"{tracked.ModuleName} was moved.");
        }, cancellationToken);

        if (result.Succeeded) navigationCache.Invalidate();
        return result;
    }

    public async Task<ModuleOperationResult> SetActiveAsync(
        long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default)
    {
        var module = await db.Modules.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null) return ModuleOperationResult.Fail("This module no longer exists.");
        if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode)) return HiddenModuleResult();
        if (!SetOriginalRowVersion(module, rowVersion, out var rowVersionError))
            return rowVersionError!;

        var deactivatedChildren = new List<Module>();
        if (!isActive && module.ModuleType == ModuleSetupConstants.TypeGroup)
        {
            var modules = await db.Modules
                .Where(m => m.DeletedAt == null && m.Id != module.Id)
                .ToListAsync(cancellationToken);
            var childrenByParent = modules
                .Where(m => m.ParentModuleId.HasValue)
                .GroupBy(m => m.ParentModuleId!.Value)
                .ToDictionary(group => group.Key, group => group.ToList());
            var pending = new Queue<long>();
            pending.Enqueue(module.Id);

            while (pending.Count > 0)
            {
                var parentId = pending.Dequeue();
                if (!childrenByParent.TryGetValue(parentId, out var children)) continue;
                foreach (var child in children)
                {
                    pending.Enqueue(child.Id);
                    if (child.IsActive) deactivatedChildren.Add(child);
                }
            }
        }

        if (module.IsActive == isActive && deactivatedChildren.Count == 0)
            return ModuleOperationResult.Ok(module.Id, "No change.");

        module.IsActive = isActive;
        module.UpdatedAt = DateTimeOffset.UtcNow;
        module.UpdatedBy = userId;
        foreach (var child in deactivatedChildren)
        {
            child.IsActive = false;
            child.UpdatedAt = DateTimeOffset.UtcNow;
            child.UpdatedBy = userId;
        }

        audit.Record(ModuleAuditAction.Update, module.Id,
            $"{(isActive ? "Activated" : "Deactivated")} module '{module.ModuleName}' ({module.ModuleCode}).",
            new
            {
                moduleId = module.Id,
                isActive,
                cascadedModuleIds = deactivatedChildren.Select(child => child.Id).ToList()
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ModuleOperationResult.Conflict();
        }

        navigationCache.Invalidate();

        var cascadeMessage = deactivatedChildren.Count == 0
            ? string.Empty
            : $" {deactivatedChildren.Count} child module{(deactivatedChildren.Count == 1 ? " was" : "s were")} also deactivated.";
        return ModuleOperationResult.Ok(module.Id,
            $"{module.ModuleName} is now {(isActive ? "active" : "inactive")}.{cascadeMessage}");
    }

    public async Task<ModuleOperationResult> DeleteAsync(
        long id, string? rowVersion, long? userId, bool canDelete, CancellationToken cancellationToken = default)
    {
        if (!canDelete)
            return ModuleOperationResult.Fail("You do not have permission to delete modules.");

        var module = await db.Modules.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null) return ModuleOperationResult.Fail("This module no longer exists.");
        if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode)) return HiddenModuleResult();
        if (!RowVersionMatches(module, rowVersion)) return ModuleOperationResult.Conflict();

        var result = await ExecuteInTransactionAsync(async ct =>
        {
            // Re-read inside the transaction so a stale confirmation cannot delete a
            // module that changed after the detail screen was rendered.
            var current = await db.Modules
                .FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, ct);
            if (current is null) return ModuleOperationResult.Fail("This module no longer exists.");
            if (!RowVersionMatches(current, rowVersion)) return ModuleOperationResult.Conflict();

            var allModules = await db.Modules
                .Where(m => m.DeletedAt == null)
                .ToListAsync(ct);
            var subtreeIds = CollectSubtreeIds(allModules, id);
            var parentId = current.ParentModuleId;
            var archivedModules = allModules.Where(m => subtreeIds.Contains(m.Id)).ToList();
            var before = Snapshot(current);
            var now = DateTimeOffset.UtcNow;

            foreach (var archivedModule in archivedModules)
            {
                archivedModule.IsActive = false;
                archivedModule.DeletedAt = now;
                archivedModule.UpdatedAt = now;
                archivedModule.UpdatedBy = userId;
            }

            // Permission rows do not have a deleted_at column. Retain them for
            // history, but revoke every capability so no user group keeps access.
            var revokedPermissions = await db.RoleModulePermissions
                .Where(permission => subtreeIds.Contains(permission.ModuleId))
                .ToListAsync(ct);
            foreach (var permission in revokedPermissions)
            {
                permission.CanView = false;
                permission.CanCreate = false;
                permission.CanEdit = false;
                permission.CanDelete = false;
                permission.CanApprove = false;
                permission.CanExport = false;
                permission.CanViewSensitive = false;
            }

            audit.Record(ModuleAuditAction.Delete, current.Id,
                $"Archived module '{current.ModuleName}' ({current.ModuleCode}), " +
                $"{archivedModules.Count - 1} descendant module(s), and revoked {revokedPermissions.Count} access-right row(s).",
                new
                {
                    before,
                    deletedAt = now,
                    archivedModules = archivedModules.Select(m => new { m.Id, m.ModuleCode, m.ModuleName }).ToList(),
                    revokedPermissionRows = revokedPermissions.Count
                });

            // Renumber remaining siblings.
            var siblings = await db.Modules
                .Where(m => m.ParentModuleId == parentId
                    && m.DeletedAt == null
                    && !subtreeIds.Contains(m.Id))
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.ModuleName)
                .ToListAsync(ct);
            RenumberSiblings(siblings, userId);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return ModuleOperationResult.Conflict();
            }

            var descendantCount = archivedModules.Count - 1;
            return ModuleOperationResult.Ok(current.Id,
                $"{current.ModuleName} was removed from the HRMS and archived in the database" +
                (descendantCount > 0 ? $" with {descendantCount} child module{(descendantCount == 1 ? "" : "s")}" : string.Empty) +
                (revokedPermissions.Count > 0 ? $"; access was revoked from {revokedPermissions.Count} user-group permission row{(revokedPermissions.Count == 1 ? "" : "s")}" : string.Empty) +
                ".");
        }, cancellationToken);

        if (result.Succeeded) navigationCache.Invalidate();
        return result;
    }

    // ---------------------------------------------------------------- helpers

    private static ModuleOperationResult HiddenModuleResult() =>
        ModuleOperationResult.Fail("This internal profile module is managed by Employee List or My Profile.");

    private static void Normalize(ModuleSaveInput input)
    {
        input.ModuleName = input.ModuleName?.Trim() ?? string.Empty;
        input.ModuleCode = input.ModuleCode?.Trim().ToUpperInvariant() ?? string.Empty;
        input.ModuleType = string.Equals(input.ModuleType, ModuleSetupConstants.TypeGroup, StringComparison.OrdinalIgnoreCase)
            ? ModuleSetupConstants.TypeGroup
            : ModuleSetupConstants.TypePage;
        input.WorkspaceScope = (input.WorkspaceScope ?? string.Empty).Trim().ToUpperInvariant();
        if (!ModuleSetupConstants.WorkspaceScopes.Contains(input.WorkspaceScope))
            input.WorkspaceScope = ModuleSetupConstants.ScopeCompany;
        input.DataScope = (input.DataScope ?? string.Empty).Trim().ToUpperInvariant();
        if (!ModuleSetupConstants.DataScopes.Contains(input.DataScope))
            input.DataScope = input.WorkspaceScope == ModuleSetupConstants.ScopeSystem
                ? ModuleSetupConstants.DataScopeOrganization
                : ModuleSetupConstants.DataScopeCompany;
        input.RouteSlug = string.IsNullOrWhiteSpace(input.RouteSlug) ? null : input.RouteSlug.Trim().ToLowerInvariant();
        input.IconKey = string.IsNullOrWhiteSpace(input.IconKey) ? null : input.IconKey.Trim().ToLowerInvariant();
        input.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
    }

    private async Task<Dictionary<string, string>> ValidateAsync(
        ModuleSaveInput input, bool isNew, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string>();
        var isGroup = input.ModuleType == ModuleSetupConstants.TypeGroup;

        if (string.IsNullOrWhiteSpace(input.ModuleName) || input.ModuleName.Length > 200)
            errors[nameof(input.ModuleName)] = "Name is required and must be 200 characters or fewer.";

        if (!CodeRegex().IsMatch(input.ModuleCode))
            errors[nameof(input.ModuleCode)] = "Code must be 3-100 characters: start with a letter, then uppercase letters, digits or underscores.";
        else if (await db.Modules.AnyAsync(m => m.ModuleCode == input.ModuleCode, cancellationToken))
            errors[nameof(input.ModuleCode)] = "This code is already in use.";

        if (isGroup)
        {
            if (input.RouteSlug is not null)
                errors[nameof(input.RouteSlug)] = "A group cannot have a route slug.";
        }
        else
        {
            if (input.RouteSlug is null)
                errors[nameof(input.RouteSlug)] = "A page must have a route slug.";
            else if (!SlugRegex().IsMatch(input.RouteSlug))
                errors[nameof(input.RouteSlug)] = "Slug must be kebab-case, for example employee-list.";
            else if (input.RouteSlug.StartsWith(ModuleSetupConstants.GroupOverviewRoutePrefix, StringComparison.OrdinalIgnoreCase))
                errors[nameof(input.RouteSlug)] = $"Slugs beginning with '{ModuleSetupConstants.GroupOverviewRoutePrefix}' are reserved for automatic group overview pages.";
            else if (await db.Modules.AnyAsync(m => m.RouteSlug == input.RouteSlug && m.DeletedAt == null, cancellationToken))
                errors[nameof(input.RouteSlug)] = "This slug is already in use.";
        }

        if (input.Description is { Length: > 500 })
            errors[nameof(input.Description)] = "Description must be 500 characters or fewer.";

        if (!ModuleSetupConstants.WorkspaceScopes.Contains(input.WorkspaceScope))
            errors[nameof(input.WorkspaceScope)] = "Choose System Administration or Company.";
        if (!ModuleSetupConstants.DataScopes.Contains(input.DataScope))
            errors[nameof(input.DataScope)] = "Choose a valid backend data scope.";
        if (input.WorkspaceScope == ModuleSetupConstants.ScopeSystem && input.DataScope is ModuleSetupConstants.DataScopeSelf or ModuleSetupConstants.DataScopeTeam)
            errors[nameof(input.DataScope)] = "SELF and TEAM data scopes belong to company pages.";

        if (!string.IsNullOrWhiteSpace(input.IconKey) && !ModuleSetupConstants.IconKeys.Contains(input.IconKey))
            errors[nameof(input.IconKey)] = "Choose a valid icon.";

        // Parent validation and depth.
        if (input.ParentModuleId is { } parentId)
        {
            var parent = await db.Modules.AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == parentId && m.DeletedAt == null, cancellationToken);
            if (parent is null)
            {
                errors[nameof(input.ParentModuleId)] = "The selected parent no longer exists.";
            }
            else
            {
                if (!ModuleCatalogPolicy.IsVisibleInSetup(parent.ModuleCode))
                    errors[nameof(input.ParentModuleId)] = "Choose a user-facing module group as the parent.";
                if (parent.ModuleType != ModuleSetupConstants.TypeGroup)
                    errors[nameof(input.ParentModuleId)] = "Only a group can be a parent.";

                var all = await db.Modules.AsNoTracking().Where(m => m.DeletedAt == null).ToListAsync(cancellationToken);
                var byId = all.ToDictionary(m => m.Id);
                var parentDepth = byId.TryGetValue(parentId, out var p) ? DepthOf(p, byId) : 0;
                if (parentDepth + 1 >= ModuleSetupConstants.MaxDepth)
                    errors[nameof(input.ParentModuleId)] = $"That parent would exceed the maximum depth of {ModuleSetupConstants.MaxDepth} levels.";
            }
        }

        _ = isNew;
        return errors;
    }

    private void RenumberSiblings(List<Module> orderedSiblings, long? userId)
    {
        for (var i = 0; i < orderedSiblings.Count; i++)
        {
            var desired = i + 1;
            if (orderedSiblings[i].SortOrder == desired) continue;
            orderedSiblings[i].SortOrder = desired;
            orderedSiblings[i].UpdatedAt = DateTimeOffset.UtcNow;
            orderedSiblings[i].UpdatedBy = userId;
        }
    }

    private bool SetOriginalRowVersion(Module module, string? rowVersion, out ModuleOperationResult? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(rowVersion)) return true;
        try
        {
            db.Entry(module).Property(x => x.RowVersion).OriginalValue = Convert.FromBase64String(rowVersion);
            return true;
        }
        catch (FormatException)
        {
            error = ModuleOperationResult.Conflict();
            return false;
        }
    }

    private static bool RowVersionMatches(Module module, string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion)) return true;
        try
        {
            return module.RowVersion.SequenceEqual(Convert.FromBase64String(rowVersion));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static object Snapshot(Module m) => new
    {
        m.ModuleName,
        m.Description,
        m.ParentModuleId,
        m.SortOrder,
        m.IsActive,
        m.WorkspaceScope,
        m.DataScope,
        m.IsSensitive,
        m.IconKey,
        m.SupportsCreate,
        m.SupportsEdit,
        m.SupportsDelete,
        m.SupportsApprove,
        m.SupportsExport
    };

    private static HashSet<long> CollectSubtreeIds(IReadOnlyList<Module> all, long rootId)
    {
        var childrenByParent = all
            .Where(m => m.ParentModuleId is not null)
            .GroupBy(m => m.ParentModuleId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToList());

        var result = new HashSet<long> { rootId };
        var queue = new Queue<long>();
        queue.Enqueue(rootId);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!childrenByParent.TryGetValue(current, out var kids)) continue;
            foreach (var kid in kids)
            {
                if (result.Add(kid)) queue.Enqueue(kid);
            }
        }

        return result;
    }

    // 0-based depth (top level = 0).
    private static int DepthOf(Module module, IReadOnlyDictionary<long, Module> byId)
    {
        var depth = 0;
        var current = module;
        var guard = 0;
        while (current.ParentModuleId is { } parentId && byId.TryGetValue(parentId, out var parent) && guard++ < 16)
        {
            depth++;
            current = parent;
        }
        return depth;
    }

    // Height of the subtree rooted at rootId, 0-based (a leaf has height 0).
    private static int SubtreeHeight(IReadOnlyList<Module> all, long rootId)
    {
        var childrenByParent = all
            .Where(m => m.ParentModuleId is not null)
            .GroupBy(m => m.ParentModuleId!.Value)
            .ToDictionary(g => g.Key, g => g.Select(m => m.Id).ToList());

        int Height(long id)
        {
            if (!childrenByParent.TryGetValue(id, out var kids) || kids.Count == 0) return 0;
            return 1 + kids.Max(Height);
        }

        return Height(rootId);
    }

    private static string BuildLabel(Module module, IReadOnlyDictionary<long, Module> byId)
    {
        var parts = new List<string> { module.ModuleName };
        var current = module;
        var guard = 0;
        while (current.ParentModuleId is { } parentId && byId.TryGetValue(parentId, out var parent) && guard++ < 16)
        {
            parts.Insert(0, parent.ModuleName);
            current = parent;
        }
        return string.Join(" › ", parts);
    }
}
