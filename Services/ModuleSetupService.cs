using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public interface IModuleSetupService
{
    Task<IReadOnlyList<ModuleTreeNode>> GetTreeAsync(CancellationToken cancellationToken = default);
    Task<ModuleDetail?> GetAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ModuleParentOption>> GetParentOptionsAsync(long? excludeSubtreeRootId, CancellationToken cancellationToken = default);

    Task<ModuleOperationResult> CreateAsync(ModuleSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> UpdateAsync(ModuleSaveInput input, long? userId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> MoveAsync(long id, ModuleMoveDirection direction, long? userId, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> MoveToParentAsync(long id, long? newParentId, long? userId, bool canEditStructure, CancellationToken cancellationToken = default, long? afterModuleId = null);
    Task<ModuleOperationResult> SetActiveAsync(long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> ArchiveAsync(long id, string? rowVersion, long? userId, bool canArchive,
        bool moveChildren, long? destinationParentId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> RestoreAsync(long id, string? rowVersion, long? userId, bool canRestore,
        bool restoreDescendants, bool replaceParent, long? newParentId, bool canEditStructure, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> SaveActionAsync(long moduleId, string actionCode, string label, string? description, long? userId, CancellationToken cancellationToken = default);
    Task<ModuleOperationResult> DeleteActionAsync(long actionId, long? userId, CancellationToken cancellationToken = default);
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
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.ModuleName)
            .ToListAsync(cancellationToken);
        modules.RemoveAll(module => !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled));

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
                IsSystem = m.IsSystem,
                DeletedAt = m.DeletedAt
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
            DeletedAt = source.DeletedAt,
            Depth = depth,
            EffectivelyHidden = ancestorHidden
        };

        foreach (var child in OrderLikeSidebar(source.Children))
        {
            node.Children.Add(BuildWithDepth(child, depth + 1, ancestorHidden || !source.IsActive || source.IsArchived));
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
            .FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (module is null || !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return null;

        var modules = await db.Modules.AsNoTracking()
            .ToListAsync(cancellationToken);
        var subtreeIds = CollectSubtreeIds(modules, id);
        var affected = modules.Where(m => subtreeIds.Contains(m.Id) && m.Id != id
            && (module.DeletedAt.HasValue ? m.DeletedAt == module.DeletedAt : m.DeletedAt == null)).ToList();
        var descendantCount = affected.Count;
        var referencingPermissions = await db.RoleModulePermissions
            .CountAsync(p => subtreeIds.Contains(p.ModuleId), cancellationToken);
        var usedByRoles = await db.RoleModulePermissions
            .Where(p => subtreeIds.Contains(p.ModuleId) && p.CanView)
            .Select(p => p.RoleId)
            .Distinct()
            .CountAsync(cancellationToken);

        var actions = await db.ModuleActions.AsNoTracking()
            .Where(a => a.ModuleId == id && a.DeletedAt == null && a.ActionCode != "parameters.default-password")
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.Id)
            .Select(a => new ModuleActionItem
            {
                Id = a.Id,
                ActionCode = a.ActionCode,
                Label = a.Label,
                Description = a.Description,
                SortOrder = a.SortOrder,
                IsActive = a.IsActive
            })
            .ToListAsync(cancellationToken);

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
            RowVersion = Convert.ToBase64String(module.RowVersion),
            DeletedAt = module.DeletedAt,
            ParentName = modules.FirstOrDefault(m => m.Id == module.ParentModuleId)?.ModuleName,
            ParentUnavailable = module.ParentModuleId.HasValue && !modules.Any(m => m.Id == module.ParentModuleId && m.DeletedAt == null),
            ProtectionReason = ProtectionReason(modules.Where(m => subtreeIds.Contains(m.Id))),
            AffectedModules = affected.Select(m => m.ModuleName).ToList(),
            RestorableDescendantCount = module.DeletedAt.HasValue ? affected.Count : 0,
            Actions = actions
        };
    }

    public async Task<IReadOnlyList<ModuleParentOption>> GetParentOptionsAsync(
        long? excludeSubtreeRootId, CancellationToken cancellationToken = default)
    {
        var all = await db.Modules.AsNoTracking().ToListAsync(cancellationToken);
        var modules = all
            .Where(m => m.DeletedAt == null && m.ModuleType == ModuleSetupConstants.TypeGroup)
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.ModuleName)
            .ToList();
        modules.RemoveAll(module => !ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled));

        // Exclude the moving node's own subtree so a module can't be parented under itself.
        var moving = all.FirstOrDefault(m => m.Id == excludeSubtreeRootId) ?? new Module { Id = -1 };
        modules.RemoveAll(parent => ValidatePlacement(all, moving, parent.Id) is not null);
        var excluded = excludeSubtreeRootId is { } rootId
            ? CollectSubtreeIds(all, rootId)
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
            return ModuleOperationResult.Fail(Loc.T("You do not have permission to create modules."));

        Normalize(input);
        var validation = await ValidateAsync(input, isNew: true, cancellationToken);
        if (validation.Count > 0) return ModuleOperationResult.FieldFail(validation);

        var result = await ExecuteInTransactionAsync(async ct =>
        {
            var siblingOrder = await db.Modules
                .Where(m => m.ParentModuleId == input.ParentModuleId && m.DeletedAt == null)
                .Select(m => (int?)m.SortOrder).MaxAsync(ct) ?? 0;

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
                SortOrder = siblingOrder + 1,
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
                return ModuleOperationResult.Fail(Loc.T("That code or slug is already in use. Reload and try again."));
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

            return ModuleOperationResult.Ok(module.Id, Loc.T("{0} was created.", module.ModuleName));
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
            return ModuleOperationResult.Fail(Loc.T("The module to update was not specified."));

        var module = await db.Modules.FirstOrDefaultAsync(m => m.Id == id && m.DeletedAt == null, cancellationToken);
        if (module is null) return ModuleOperationResult.Fail(Loc.T("This module no longer exists."));
        if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return HiddenModuleResult();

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
        var allModules = await db.Modules.AsNoTracking().ToListAsync(cancellationToken);
        var branchIds = CollectSubtreeIds(allModules, id);
        var protection = ProtectionReason(allModules.Where(m => branchIds.Contains(m.Id)));
        if (!input.IsActive && protection is not null) return ModuleOperationResult.Fail(protection);
        if (RecoveryRoutes.Contains(module.RouteSlug ?? string.Empty) && canEditStructure
            && (!input.SupportsEdit || input.WorkspaceScope != module.WorkspaceScope || input.DataScope != module.DataScope))
            return ModuleOperationResult.Fail(Loc.T("Keep this required setup page's edit capability, ownership and data scope so administrators can recover access."));
        if (string.IsNullOrWhiteSpace(input.ModuleName) || input.ModuleName.Length > 200)
            errors[nameof(input.ModuleName)] = Loc.T("Name is required and must be 200 characters or fewer.");
        if (input.Description is { Length: > 500 })
            errors[nameof(input.Description)] = Loc.T("Description must be 500 characters or fewer.");
        if (!isGroup || module.ParentModuleId is not null)
        {
            // icon only meaningful for top-level groups; ignore otherwise (cleared below).
        }
        else if (!string.IsNullOrWhiteSpace(input.IconKey) && !ModuleSetupConstants.IconKeys.Contains(input.IconKey))
        {
            errors[nameof(input.IconKey)] = Loc.T("Choose a valid icon.");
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
        return ModuleOperationResult.Ok(module.Id, Loc.T("{0} was saved.", module.ModuleName));
    }

    public Task<ModuleOperationResult> MoveAsync(
        long id, ModuleMoveDirection direction, long? userId, CancellationToken cancellationToken = default) =>
        ExecuteLifecycleAsync(async ct =>
        {
            var all = await db.Modules.ToListAsync(ct);
            var module = all.FirstOrDefault(m => m.Id == id && m.DeletedAt == null);
            if (module is null) return ModuleOperationResult.Fail(Loc.T("This module is archived or unavailable."));
            if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return HiddenModuleResult();
            // Sidebar renders direct pages before groups. Move within the same kind
            // so Up/Down always produces a visible change in that ordering.
            var siblings = all.Where(m => m.ParentModuleId == module.ParentModuleId
                    && m.DeletedAt == null && m.ModuleType == module.ModuleType)
                .OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToList();
            var index = siblings.FindIndex(m => m.Id == id);
            var target = direction == ModuleMoveDirection.Up ? index - 1 : index + 1;
            if (index < 0 || target < 0 || target >= siblings.Count)
                return ModuleOperationResult.Fail(Loc.T("The module is already at the edge of its group."));
            (siblings[index], siblings[target]) = (siblings[target], siblings[index]);
            var otherKind = all.Where(m => m.ParentModuleId == module.ParentModuleId
                    && m.DeletedAt == null && m.ModuleType != module.ModuleType)
                .OrderBy(m => m.SortOrder).ThenBy(m => m.Id);
            RenumberSiblings((module.ModuleType == ModuleSetupConstants.TypePage
                ? siblings.Concat(otherKind) : otherKind.Concat(siblings)).ToList(), userId);
            audit.Record(ModuleAuditAction.Update, id,
                $"Moved '{module.ModuleName}' {direction.ToString().ToLowerInvariant()}.",
                new { moduleId = id, direction = direction.ToString(), module.SortOrder });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ModuleOperationResult.Conflict(); }
            return ModuleOperationResult.Ok(id, Loc.T("Order updated."));
        }, cancellationToken);

    public Task<ModuleOperationResult> MoveToParentAsync(
        long id, long? newParentId, long? userId, bool canEditStructure, CancellationToken cancellationToken = default, long? afterModuleId = null)
    {
        if (!canEditStructure)
            return Task.FromResult(ModuleOperationResult.Fail(Loc.T("You do not have permission to move modules between groups.")));
        return ExecuteLifecycleAsync(async ct =>
        {
            var all = await db.Modules.ToListAsync(ct);
            var module = all.FirstOrDefault(m => m.Id == id && m.DeletedAt == null);
            if (module is null) return ModuleOperationResult.Fail(Loc.T("This module is archived or unavailable."));
            if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return HiddenModuleResult();
            var error = ValidatePlacement(all, module, newParentId);
            if (error is not null) return ModuleOperationResult.Fail(error);
            if (module.ParentModuleId == newParentId) return ModuleOperationResult.Ok(id, Loc.T("No change."));
            var destination = all.Where(m => m.ParentModuleId == newParentId && m.DeletedAt == null)
                .OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToList();
            var insertIndex = destination.Count;
            if (afterModuleId is { } anchorId)
            {
                var anchorIndex = destination.FindIndex(m => m.Id == anchorId && m.ModuleType == module.ModuleType
                    && ModuleCatalogPolicy.IsVisibleInSetup(m.ModuleCode, db.CompanyAuthorizationEnabled));
                if (anchorIndex < 0)
                    return ModuleOperationResult.Fail(Loc.T("The drop target has moved or is unavailable. Refresh the module list and try again."));
                insertIndex = anchorIndex + 1;
            }

            var oldParent = module.ParentModuleId;
            module.ParentModuleId = newParentId;
            module.UpdatedAt = DateTimeOffset.UtcNow;
            module.UpdatedBy = userId;
            RenumberParent(all, oldParent, userId);
            destination.Insert(insertIndex, module);
            RenumberSiblings(destination, userId);
            audit.Record(ModuleAuditAction.Update, id, $"Moved '{module.ModuleName}' to a new parent.",
                new { moduleId = id, fromParentId = oldParent, toParentId = newParentId, afterModuleId });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ModuleOperationResult.Conflict(); }
            return ModuleOperationResult.Ok(id, Loc.T("{0} was moved.", module.ModuleName));
        }, cancellationToken);
    }

    public Task<ModuleOperationResult> SetActiveAsync(
        long id, bool isActive, string? rowVersion, long? userId, CancellationToken cancellationToken = default) =>
        ExecuteLifecycleAsync(async ct =>
        {
            var all = await db.Modules.ToListAsync(ct);
            var module = all.FirstOrDefault(m => m.Id == id && m.DeletedAt == null);
            if (module is null) return ModuleOperationResult.Fail(Loc.T("This module is archived or unavailable."));
            if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return HiddenModuleResult();
            if (string.IsNullOrWhiteSpace(rowVersion) || !RowVersionMatches(module, rowVersion)) return ModuleOperationResult.Conflict();
            var branchIds = CollectSubtreeIds(all, id);
            var reason = ProtectionReason(all.Where(m => branchIds.Contains(m.Id)));
            if (!isActive && reason is not null) return ModuleOperationResult.Fail(reason);
            if (module.IsActive == isActive) return ModuleOperationResult.Ok(id, Loc.T("No change."));
            module.IsActive = isActive;
            module.UpdatedAt = DateTimeOffset.UtcNow;
            module.UpdatedBy = userId;
            // Children keep their individual states and grants. Navigation blocks
            // the whole branch while an ancestor is disabled.
            audit.Record(ModuleAuditAction.Update, id,
                $"{(isActive ? "Activated" : "Deactivated")} '{module.ModuleName}'; saved permissions retained.",
                new { moduleId = id, isActive });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ModuleOperationResult.Conflict(); }
            return ModuleOperationResult.Ok(id,
                isActive ? Loc.T("{0} is now active. Saved permissions were preserved.", module.ModuleName) : Loc.T("{0} is now disabled. Saved permissions were preserved.", module.ModuleName));
        }, cancellationToken);

    // ---------------------------------------------------------------- helpers

    private static ModuleOperationResult HiddenModuleResult() =>
        ModuleOperationResult.Fail(Loc.T("This internal profile module is managed by Employee List or My Profile."));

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
            errors[nameof(input.ModuleName)] = Loc.T("Name is required and must be 200 characters or fewer.");

        if (!CodeRegex().IsMatch(input.ModuleCode))
            errors[nameof(input.ModuleCode)] = Loc.T("Code must be 3-100 characters: start with a letter, then uppercase letters, digits or underscores.");
        else if (await db.Modules.AnyAsync(m => m.ModuleCode == input.ModuleCode, cancellationToken))
            errors[nameof(input.ModuleCode)] = Loc.T("This code is already in use.");

        if (isGroup)
        {
            if (input.RouteSlug is not null)
                errors[nameof(input.RouteSlug)] = Loc.T("A group cannot have a route slug.");
        }
        else
        {
            if (input.RouteSlug is null)
                errors[nameof(input.RouteSlug)] = Loc.T("A page must have a route slug.");
            else if (!SlugRegex().IsMatch(input.RouteSlug))
                errors[nameof(input.RouteSlug)] = Loc.T("Slug must be kebab-case, for example employee-list.");
            else if (await db.Modules.AnyAsync(m => m.RouteSlug == input.RouteSlug, cancellationToken))
                errors[nameof(input.RouteSlug)] = Loc.T("This slug is already in use, possibly by an archived page. Restore the existing page instead.");
        }

        if (input.Description is { Length: > 500 })
            errors[nameof(input.Description)] = Loc.T("Description must be 500 characters or fewer.");

        if (!ModuleSetupConstants.WorkspaceScopes.Contains(input.WorkspaceScope))
            errors[nameof(input.WorkspaceScope)] = Loc.T("Choose System Administration or Company.");
        if (!ModuleSetupConstants.DataScopes.Contains(input.DataScope))
            errors[nameof(input.DataScope)] = Loc.T("Choose a valid backend data scope.");
        if (input.WorkspaceScope == ModuleSetupConstants.ScopeSystem && input.DataScope is ModuleSetupConstants.DataScopeSelf or ModuleSetupConstants.DataScopeTeam)
            errors[nameof(input.DataScope)] = Loc.T("SELF and TEAM data scopes belong to company pages.");

        if (!string.IsNullOrWhiteSpace(input.IconKey) && !ModuleSetupConstants.IconKeys.Contains(input.IconKey))
            errors[nameof(input.IconKey)] = Loc.T("Choose a valid icon.");

        // Parent validation and depth.
        if (input.ParentModuleId is { } parentId)
        {
            var parent = await db.Modules.AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == parentId && m.DeletedAt == null, cancellationToken);
            if (parent is null)
            {
                errors[nameof(input.ParentModuleId)] = Loc.T("The selected parent no longer exists.");
            }
            else
            {
                if (!ModuleCatalogPolicy.IsVisibleInSetup(parent.ModuleCode))
                    errors[nameof(input.ParentModuleId)] = Loc.T("Choose a user-facing module group as the parent.");
                if (parent.ModuleType != ModuleSetupConstants.TypeGroup)
                    errors[nameof(input.ParentModuleId)] = Loc.T("Only a group can be a parent.");

                var all = await db.Modules.AsNoTracking().Where(m => m.DeletedAt == null).ToListAsync(cancellationToken);
                var byId = all.ToDictionary(m => m.Id);
                var parentDepth = byId.TryGetValue(parentId, out var p) ? DepthOf(p, byId) : 0;
                if (parentDepth + 1 >= ModuleSetupConstants.MaxDepth)
                    errors[nameof(input.ParentModuleId)] = Loc.T("That parent would exceed the maximum depth of {0} levels.", ModuleSetupConstants.MaxDepth);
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

        var visiting = new HashSet<long>();
        int Height(long id)
        {
            if (!visiting.Add(id)) return ModuleSetupConstants.MaxDepth;
            if (!childrenByParent.TryGetValue(id, out var kids) || kids.Count == 0) return 0;
            var height = 1 + kids.Max(Height);
            visiting.Remove(id);
            return height;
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

    public async Task<ModuleOperationResult> SaveActionAsync(long moduleId, string actionCode, string label, string? description, long? userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actionCode) || string.IsNullOrWhiteSpace(label))
            return ModuleOperationResult.Fail(Loc.T("Action code and label are required."));

        var code = actionCode.Trim().ToLowerInvariant();
        var existing = await db.ModuleActions.FirstOrDefaultAsync(a => a.ModuleId == moduleId && a.ActionCode == code && a.DeletedAt == null, cancellationToken);
        if (existing is not null)
        {
            existing.Label = label.Trim();
            existing.Description = description?.Trim();
            existing.UpdatedAt = DateTimeOffset.UtcNow;
            existing.UpdatedBy = userId;
        }
        else
        {
            db.ModuleActions.Add(new ModuleAction
            {
                ModuleId = moduleId,
                ActionCode = code,
                Label = label.Trim(),
                Description = description?.Trim(),
                CreatedAt = DateTimeOffset.UtcNow,
                CreatedBy = userId
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        navigationCache.Invalidate();
        return ModuleOperationResult.Ok(moduleId, Loc.T("Saved action '{0}'.", code));
    }

    public async Task<ModuleOperationResult> DeleteActionAsync(long actionId, long? userId, CancellationToken cancellationToken = default)
    {
        var action = await db.ModuleActions.FirstOrDefaultAsync(a => a.Id == actionId && a.DeletedAt == null, cancellationToken);
        if (action is null) return ModuleOperationResult.Fail(Loc.T("Action not found."));
        action.DeletedAt = DateTimeOffset.UtcNow;
        action.UpdatedBy = userId;
        await db.SaveChangesAsync(cancellationToken);
        navigationCache.Invalidate();
        return ModuleOperationResult.Ok(action.ModuleId, Loc.T("Deleted action '{0}'.", action.ActionCode));
    }
}
