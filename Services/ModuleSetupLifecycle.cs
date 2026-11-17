using System.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

public sealed partial class ModuleSetupService
{
    private static readonly HashSet<string> RecoveryRoutes = new(StringComparer.OrdinalIgnoreCase)
    {
        "module-setup", "access-right-setup", "user-group-setup",
        "user-access-group-setup", "company-access-setup", "platform-access-rights", "platform-memberships", "shared-course-library"
    };

    private static string? ProtectionReason(IEnumerable<Module> modules) =>
        modules.Any(m => m.RouteSlug is not null && RecoveryRoutes.Contains(m.RouteSlug))
            ? Loc.T("This item contains a required setup page. Keep it available so administrators can manage modules and restore access.")
            : null;

    private async Task<ModuleOperationResult> ExecuteLifecycleAsync(
        Func<CancellationToken, Task<ModuleOperationResult>> work, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync(async ct =>
        {
            // Each retry reads a fresh hierarchy; serializable isolation also prevents
            // a child from being inserted or moved into a branch during the operation.
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var outcome = await work(ct);
            if (outcome.Succeeded) await tx.CommitAsync(ct);
            else
            {
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
            }
            return outcome;
        }, cancellationToken);
        if (result.Succeeded) navigationCache.Invalidate();
        return result;
    }

    public Task<ModuleOperationResult> ArchiveAsync(
        long id, string? rowVersion, long? userId, bool canArchive,
        bool moveChildren, long? destinationParentId, bool canEditStructure,
        CancellationToken cancellationToken = default)
    {
        if (!canArchive) return Task.FromResult(ModuleOperationResult.Fail(Loc.T("You do not have permission to archive modules.")));
        if (moveChildren && !canEditStructure)
            return Task.FromResult(ModuleOperationResult.Fail(Loc.T("You do not have permission to move child modules.")));

        return ExecuteLifecycleAsync(async ct =>
        {
            var all = await db.Modules.ToListAsync(ct);
            var module = all.FirstOrDefault(m => m.Id == id && m.DeletedAt == null);
            if (module is null) return ModuleOperationResult.Fail(Loc.T("This module is already archived or unavailable."));
            if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return HiddenModuleResult();
            if (string.IsNullOrWhiteSpace(rowVersion) || !RowVersionMatches(module, rowVersion)) return ModuleOperationResult.Conflict();

            var live = all.Where(m => m.DeletedAt == null).ToList();
            var subtreeIds = CollectSubtreeIds(live, id);
            var archived = live.Where(m => subtreeIds.Contains(m.Id)).ToList();
            // Required recovery pages cannot be removed, including through a parent.
            var reason = ProtectionReason(archived);
            if (reason is not null) return ModuleOperationResult.Fail(reason);
            var oldParent = module.ParentModuleId;
            var now = DateTimeOffset.UtcNow;
            if (moveChildren)
            {
                if (destinationParentId is { } targetId && subtreeIds.Contains(targetId))
                    return ModuleOperationResult.Fail(Loc.T("Choose a destination outside the group being archived."));
                var children = live.Where(m => m.ParentModuleId == id).ToList();
                foreach (var child in children)
                {
                    var error = ValidatePlacement(all, child, destinationParentId);
                    if (error is not null) return ModuleOperationResult.Fail(error);
                }
                foreach (var child in children.OrderBy(m => m.SortOrder).ThenBy(m => m.Id))
                {
                    child.ParentModuleId = destinationParentId;
                    child.SortOrder = NextSortOrder(all, destinationParentId, child.Id);
                    child.UpdatedAt = now;
                    child.UpdatedBy = userId;
                }
                archived = [module];
            }
            foreach (var item in archived)
            {
                item.IsActive = false;
                item.DeletedAt = now;
                item.UpdatedAt = now;
                item.UpdatedBy = userId;
            }
            // deleted_at and is_active are the effective access boundary. Permission
            // rows remain intact, including grants belonging to other companies.
            var archivedIds = archived.Select(m => m.Id).ToArray();
            var permissionCount = await db.RoleModulePermissions.CountAsync(p => archivedIds.Contains(p.ModuleId), ct);
            RenumberParent(all, oldParent, userId);
            if (moveChildren) RenumberParent(all, destinationParentId, userId);
            audit.Record(ModuleAuditAction.Archive, id,
                $"Archived '{module.ModuleName}' and {archived.Count - 1} descendants; preserved {permissionCount} permission rows.",
                new { archivedAt = now, archivedIds, moveChildren, destinationParentId, preservedPermissionRows = permissionCount });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ModuleOperationResult.Conflict(); }
            return ModuleOperationResult.Ok(id, Loc.T("{0} was archived. Saved permissions were preserved.", module.ModuleName));
        }, cancellationToken);
    }

    public Task<ModuleOperationResult> RestoreAsync(
        long id, string? rowVersion, long? userId, bool canRestore,
        bool restoreDescendants, bool replaceParent, long? newParentId, bool canEditStructure,
        CancellationToken cancellationToken = default)
    {
        if (!canRestore) return Task.FromResult(ModuleOperationResult.Fail(Loc.T("You do not have permission to restore modules.")));
        if (replaceParent && !canEditStructure)
            return Task.FromResult(ModuleOperationResult.Fail(Loc.T("You do not have permission to choose a new parent.")));

        return ExecuteLifecycleAsync(async ct =>
        {
            var all = await db.Modules.ToListAsync(ct);
            var module = all.FirstOrDefault(m => m.Id == id && m.DeletedAt.HasValue);
            if (module is null) return ModuleOperationResult.Fail(Loc.T("This module is no longer archived."));
            if (!ModuleCatalogPolicy.IsVisibleInSetup(module.ModuleCode,db.CompanyAuthorizationEnabled)) return HiddenModuleResult();
            if (string.IsNullOrWhiteSpace(rowVersion) || !RowVersionMatches(module, rowVersion)) return ModuleOperationResult.Conflict();
            var destination = replaceParent ? newParentId : module.ParentModuleId;
            var error = ValidatePlacement(all, module, destination);
            if (error is not null) return ModuleOperationResult.Fail(error);

            var restored = new List<Module> { module };
            if (restoreDescendants)
            {
                // A batch is identified by its shared deletion timestamp. Traverse
                // only this batch, never a separately archived descendant branch.
                var queue = new Queue<long>();
                queue.Enqueue(id);
                var seen = new HashSet<long> { id };
                while (queue.TryDequeue(out var parentId))
                    foreach (var child in all.Where(m => m.ParentModuleId == parentId && m.DeletedAt == module.DeletedAt))
                        if (seen.Add(child.Id)) { restored.Add(child); queue.Enqueue(child.Id); }
            }
            var restoredIds = restored.Select(m => m.Id).ToHashSet();
            if (restored.Any(item => item.RouteSlug is not null && all.Any(other => other.Id != item.Id
                    && (other.DeletedAt == null || restoredIds.Contains(other.Id))
                    && string.Equals(other.RouteSlug, item.RouteSlug, StringComparison.OrdinalIgnoreCase))))
                return ModuleOperationResult.Fail(Loc.T("A restored route conflicts with an existing page. Resolve the duplicate before restoring."));

            var originalParent = module.ParentModuleId;
            module.ParentModuleId = destination;
            var archiveTime = module.DeletedAt;
            // Retain the former ordering as far as possible, then remove collisions.
            foreach (var item in restored)
            {
                item.DeletedAt = null;
                item.IsActive = false;
                item.UpdatedAt = DateTimeOffset.UtcNow;
                item.UpdatedBy = userId;
            }
            foreach (var parent in restored.Select(m => m.ParentModuleId).Append(originalParent).Distinct())
                RenumberParent(all, parent, userId);
            audit.Record(ModuleAuditAction.Restore, id,
                $"Restored '{module.ModuleName}' and {restored.Count - 1} descendants as disabled; saved permissions retained.",
                new { archiveTime, restoredIds, originalParent, destination, restoreDescendants });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ModuleOperationResult.Conflict(); }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            { return ModuleOperationResult.Fail(Loc.T("A code or route is already in use. Resolve the conflict before restoring.")); }
            return ModuleOperationResult.Ok(id, Loc.T("{0} was restored as disabled. Review its placement and saved access rights before activating it.", module.ModuleName));
        }, cancellationToken);
    }

    private static string? ValidatePlacement(IReadOnlyList<Module> all, Module module, long? parentId)
    {
        if (parentId is null) return SubtreeHeight(all, module.Id) + 1 > ModuleSetupConstants.MaxDepth
            ? Loc.T("This hierarchy exceeds the maximum supported depth.") : null;
        var parent = all.FirstOrDefault(m => m.Id == parentId && m.DeletedAt == null);
        if (parent is null) return Loc.T("The original or selected parent is archived or unavailable. Choose a valid parent before continuing.");
        if (parent.ModuleType != ModuleSetupConstants.TypeGroup || !ModuleCatalogPolicy.IsVisibleInSetup(parent.ModuleCode))
            return Loc.T("Choose a user-facing group as the parent.");
        if (CollectSubtreeIds(all, module.Id).Contains(parent.Id))
            return Loc.T("A module cannot be placed beneath itself or one of its descendants.");
        var byId = all.ToDictionary(m => m.Id);
        var branchIds = CollectSubtreeIds(all, module.Id);
        var protectedBranch = ProtectionReason(all.Where(m => branchIds.Contains(m.Id))) is not null;
        var visited = new HashSet<long>();
        var current = parent;
        while (true)
        {
            if (!visited.Add(current.Id)) return Loc.T("The selected parent has a circular hierarchy.");
            if (current.DeletedAt.HasValue) return Loc.T("The selected parent belongs to an archived group. Restore its parent first.");
            if (protectedBranch && !current.IsActive) return Loc.T("Required setup pages cannot be moved under a disabled group.");
            if (current.ParentModuleId is not { } ancestorId) break;
            if (!byId.TryGetValue(ancestorId, out current!)) return Loc.T("The selected parent has an unavailable ancestor.");
        }
        if (DepthOf(parent, byId) + 2 + SubtreeHeight(all, module.Id) > ModuleSetupConstants.MaxDepth)
            return Loc.T("That placement would exceed {0} levels.", ModuleSetupConstants.MaxDepth);
        return null;
    }

    private static int NextSortOrder(IReadOnlyList<Module> all, long? parentId, long excludingId) =>
        all.Where(m => m.Id != excludingId && m.ParentModuleId == parentId && m.DeletedAt == null)
            .Select(m => m.SortOrder).DefaultIfEmpty(0).Max() + 1;

    private void RenumberParent(IReadOnlyList<Module> all, long? parentId, long? userId) =>
        RenumberSiblings(all.Where(m => m.ParentModuleId == parentId && m.DeletedAt == null)
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Id).ToList(), userId);
}
