using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class ModuleLifecycleTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static Module NewModule(long? parent = null, bool group = false, string? route = null) => new()
    {
        ModuleCode = "TEST_" + Guid.NewGuid().ToString("N").ToUpperInvariant(),
        ModuleName = "Lifecycle test " + Guid.NewGuid().ToString("N"), ParentModuleId = parent, ModuleType = group ? "GROUP" : "PAGE",
        RouteSlug = group ? null : route ?? "test-" + Guid.NewGuid().ToString("N"),
        IsActive = true, WorkspaceScope = "COMPANY", DataScope = "COMPANY", SupportsEdit = true,
        SupportsCreate = true, SupportsDelete = true, SupportsApprove = true, SupportsExport = true,
        IsSensitive = true, CreatedAt = DateTimeOffset.UtcNow, SortOrder = 1
    };

    private static IHttpContextAccessor Context(long? userId = null, string role = "TEST") => new FixedContextAccessor
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.NameIdentifier, (userId ?? 1).ToString()),
                new Claim(ClaimTypes.Role, role), new Claim(CompanyClaims.CompanyId, "1")
            }, "test"))
        }
    };

    private static ModuleSetupService Service(HrmsDbContext db, NavigationCacheSignal signal) =>
        new(db, new ModuleAuditWriter(new HrmsAuditWriter(db, Context())), signal);

    private static string Version(Module m) => Convert.ToBase64String(m.RowVersion);

    private static RoleModulePermission Grant(Module m, long roleId, long companyId) => new()
    {
        ModuleId = m.Id, RoleId = roleId, CompanyId = companyId,
        CanView = true, CanCreate = true, CanEdit = true, CanDelete = true,
        CanApprove = true, CanExport = true, CanViewSensitive = true
    };

    [Fact]
    public async Task ArchiveAndRestoreRetainAllGrantsAcrossCompanies()
    {
        await using var db = fixture.NewContext();
        var module = NewModule(); db.Modules.Add(module); await db.SaveChangesAsync();
        db.RoleModulePermissions.AddRange(Grant(module, 9871, 1), Grant(module, 9871, 2)); await db.SaveChangesAsync();
        var original = await db.RoleModulePermissions.AsNoTracking().Where(p => p.ModuleId == module.Id).ToListAsync();
        var signal = new NavigationCacheSignal(); var service = Service(db, signal);
        Assert.True((await service.ArchiveAsync(module.Id, Version(module), 1, true, false, null, true)).Succeeded);
        var archived = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == module.Id);
        Assert.NotNull(archived.DeletedAt); Assert.False(archived.IsActive); Assert.True(signal.Version > 0);
        Assert.True((await service.RestoreAsync(module.Id, Version(archived), 1, true, false, false, null, true)).Succeeded);
        var restored = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == module.Id);
        Assert.Null(restored.DeletedAt); Assert.False(restored.IsActive);
        var grants = await db.RoleModulePermissions.AsNoTracking().Where(p => p.ModuleId == module.Id).ToListAsync();
        Assert.Equal(original.Select(p => p.Id).Order(), grants.Select(p => p.Id).Order());
        Assert.All(grants, p => Assert.True(p.CanView && p.CanCreate && p.CanEdit && p.CanDelete && p.CanApprove && p.CanExport && p.CanViewSensitive));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GroupRestoreRespectsExplicitDescendantChoiceAndSeparateArchives(bool restoreChildren)
    {
        await using var db = fixture.NewContext();
        var root = NewModule(group: true); db.Modules.Add(root); await db.SaveChangesAsync();
        var child = NewModule(root.Id); var independent = NewModule(root.Id);
        db.Modules.AddRange(child, independent); await db.SaveChangesAsync();
        var service = Service(db, new());
        Assert.True((await service.ArchiveAsync(independent.Id, Version(independent), 1, true, false, null, true)).Succeeded);
        var separateTime = (await db.Modules.AsNoTracking().SingleAsync(m => m.Id == independent.Id)).DeletedAt;
        Assert.True((await service.ArchiveAsync(root.Id, Version(root), 1, true, false, null, true)).Succeeded);
        var archivedRoot = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == root.Id);
        Assert.True((await service.RestoreAsync(root.Id, Version(archivedRoot), 1, true, restoreChildren, false, null, true)).Succeeded);
        Assert.Equal(restoreChildren, (await db.Modules.AsNoTracking().SingleAsync(m => m.Id == child.Id)).DeletedAt is null);
        Assert.Equal(separateTime, (await db.Modules.AsNoTracking().SingleAsync(m => m.Id == independent.Id)).DeletedAt);
        Assert.False((await db.Modules.AsNoTracking().SingleAsync(m => m.Id == root.Id)).IsActive);
    }

    [Fact]
    public async Task ParentMustBeAvailableAndMovesCannotCreateCycles()
    {
        await using var db = fixture.NewContext();
        var root = NewModule(group: true); var destination = NewModule(group: true);
        db.Modules.AddRange(root, destination); await db.SaveChangesAsync();
        var child = NewModule(root.Id, group: true); db.Modules.Add(child); await db.SaveChangesAsync();
        var page = NewModule(child.Id); db.Modules.Add(page); await db.SaveChangesAsync();
        var service = Service(db, new());
        Assert.False((await service.MoveToParentAsync(root.Id, child.Id, 1, true)).Succeeded);
        Assert.False((await service.ArchiveAsync(root.Id, Version(root), 1, true, true, child.Id, true)).Succeeded);
        Assert.Null((await db.Modules.AsNoTracking().SingleAsync(m => m.Id == root.Id)).DeletedAt);
        Assert.True((await service.ArchiveAsync(root.Id, Version(root), 1, true, false, null, true)).Succeeded);
        var archivedPage = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == page.Id);
        Assert.False((await service.RestoreAsync(page.Id, Version(archivedPage), 1, true, false, false, null, true)).Succeeded);
        Assert.True((await service.RestoreAsync(page.Id, Version(archivedPage), 1, true, false, true, destination.Id, true)).Succeeded);
        Assert.Equal(destination.Id, (await db.Modules.AsNoTracking().SingleAsync(m => m.Id == page.Id)).ParentModuleId);
    }

    [Fact]
    public async Task MoveChildrenArchivesOnlyContainerAndNormalizesDestinationOrder()
    {
        await using var db = fixture.NewContext();
        var root = NewModule(group: true); var destination = NewModule(group: true);
        db.Modules.AddRange(root, destination); await db.SaveChangesAsync();
        var child = NewModule(root.Id); var sibling = NewModule(destination.Id); sibling.SortOrder = 1;
        db.Modules.AddRange(child, sibling); await db.SaveChangesAsync();
        var service = Service(db, new());
        Assert.True((await service.ArchiveAsync(root.Id, Version(root), 1, true, true, destination.Id, true)).Succeeded);
        var moved = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == child.Id);
        Assert.Equal(destination.Id, moved.ParentModuleId); Assert.True(moved.IsActive); Assert.Null(moved.DeletedAt);
        var orders = await db.Modules.Where(m => m.ParentModuleId == destination.Id && m.DeletedAt == null).Select(m => m.SortOrder).ToListAsync();
        Assert.Equal(orders.Count, orders.Distinct().Count());
    }

    [Fact]
    public async Task RecoveryPagesAndAncestorsCannotBeArchivedOrDisabledEvenViaEdit()
    {
        await using var db = fixture.NewContext();
        var root = NewModule(group: true); db.Modules.Add(root); await db.SaveChangesAsync();
        var recovery = NewModule(root.Id, route: "module-setup"); recovery.IsSystem = true;
        db.Modules.Add(recovery); await db.SaveChangesAsync();
        var service = Service(db, new());
        Assert.False((await service.ArchiveAsync(root.Id, Version(root), 1, true, false, null, true)).Succeeded);
        Assert.False((await service.SetActiveAsync(root.Id, false, Version(root), 1)).Succeeded);
        Assert.False((await service.UpdateAsync(new ModuleSaveInput { Id = root.Id, ModuleName = root.ModuleName, IsActive = false }, 1, false)).Succeeded);
        // System ownership alone does not make an unrelated page protected.
        var ordinary = NewModule(); ordinary.IsSystem = true; db.Modules.Add(ordinary); await db.SaveChangesAsync();
        Assert.True((await service.ArchiveAsync(ordinary.Id, Version(ordinary), 1, true, false, null, true)).Succeeded);
    }

    [Fact]
    public async Task StaleVersionsAndMissingManagementAccessCannotMutateRecords()
    {
        await using var db = fixture.NewContext();
        var module = NewModule(); db.Modules.Add(module); await db.SaveChangesAsync();
        var service = Service(db, new()); var oldVersion = Version(module);
        module.Description = "changed"; await db.SaveChangesAsync();
        Assert.True((await service.ArchiveAsync(module.Id, oldVersion, 1, true, false, null, true)).IsConcurrencyConflict);
        Assert.False((await service.ArchiveAsync(module.Id, Version(module), 1, false, false, null, true)).Succeeded);
        Assert.True((await service.ArchiveAsync(module.Id, Version(module), 1, true, false, null, true)).Succeeded);
        var archived = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == module.Id);
        Assert.False((await service.RestoreAsync(module.Id, Version(archived), 1, false, false, false, null, true)).Succeeded);
        Assert.NotNull((await db.Modules.AsNoTracking().SingleAsync(m => m.Id == module.Id)).DeletedAt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DisabledAndArchivedAncestorsBlockSidebarRoutesAndEffectiveGrants(bool systemAccount)
    {
        await using var db = fixture.NewContext();
        var role = new Role { RoleCode = "TEST_" + Guid.NewGuid().ToString("N"), RoleName = "Lifecycle role", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.Add(role); await db.SaveChangesAsync();
        var userId = await fixture.AddUserAsync(Guid.NewGuid() + "@test.local");
        db.UserRoles.Add(new UserRole { UserId = userId, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) });
        var root = NewModule(group: true); db.Modules.Add(root); await db.SaveChangesAsync();
        var page = NewModule(root.Id); db.Modules.Add(page); await db.SaveChangesAsync();
        db.RoleModulePermissions.Add(Grant(page, role.Id, 1)); await db.SaveChangesAsync();
        var http = Context(userId, role.RoleCode); var signal = new NavigationCacheSignal();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var nav = new NavigationPermissionService(db, new RoleDashboardCatalog(), cache, signal,
            Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 60,
                SystemAccountRoleCodes = systemAccount ? [role.RoleCode] : [], BypassRoleCodes = [] }),
            NullLogger<NavigationPermissionService>.Instance, http);
        var service = Service(db, signal); var actor = http.HttpContext!.User;
        Assert.NotNull(await nav.GetModuleAccessAsync(actor, page.RouteSlug));
        Assert.True((await service.SetActiveAsync(root.Id, false, Version(root), userId)).Succeeded);
        Assert.True((await db.Modules.AsNoTracking().SingleAsync(m => m.Id == page.Id)).IsActive);
        Assert.Null(await nav.GetModuleAccessAsync(actor, page.RouteSlug));
        Assert.DoesNotContain(page.Id, (await nav.GetEffectiveAccessByModuleIdAsync(actor))!.Keys);
        Assert.DoesNotContain((await nav.GetDefinitionAsync(actor))!.Groups, g => g.Title == root.ModuleName);
        var disabled = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == root.Id);
        Assert.True((await service.SetActiveAsync(root.Id, true, Version(disabled), userId)).Succeeded);
        Assert.NotNull(await nav.GetModuleAccessAsync(actor, page.RouteSlug));
        var active = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == root.Id);
        Assert.True((await service.ArchiveAsync(root.Id, Version(active), userId, true, false, null, true)).Succeeded);
        Assert.Null(await nav.GetModuleAccessAsync(actor, page.RouteSlug));
        var archived = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == root.Id);
        Assert.True((await service.RestoreAsync(root.Id, Version(archived), userId, true, true, false, null, true)).Succeeded);
        Assert.Null(await nav.GetModuleAccessAsync(actor, page.RouteSlug));
    }

    [Fact]
    public async Task SavingAccessMatrixDoesNotClearArchivedPermissionsAndMarksDisabledBranches()
    {
        await using var db = fixture.NewContext();
        var role = new Role { RoleCode = "TEST_" + Guid.NewGuid().ToString("N"), RoleName = "Matrix role", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.Add(role); var parent = NewModule(group: true); db.Modules.Add(parent); await db.SaveChangesAsync();
        var page = NewModule(parent.Id); var archivedPage = NewModule(); db.Modules.AddRange(page, archivedPage); await db.SaveChangesAsync();
        db.RoleModulePermissions.AddRange(Grant(page, role.Id, 1), Grant(archivedPage, role.Id, 1)); await db.SaveChangesAsync();
        var signal = new NavigationCacheSignal(); var service = Service(db, signal);
        Assert.True((await service.ArchiveAsync(archivedPage.Id, Version(archivedPage), 1, true, false, null, true)).Succeeded);
        var currentParent = await db.Modules.AsNoTracking().SingleAsync(m => m.Id == parent.Id);
        Assert.True((await service.SetActiveAsync(parent.Id, false, Version(currentParent), 1)).Succeeded);
        var http = Context(); var matrixService = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), signal, new CurrentCompanyContext(http));
        var matrix = (await matrixService.GetMatrixAsync(role.Id))!;
        Assert.DoesNotContain(matrix.Rows, row => row.ModuleId == archivedPage.Id);
        Assert.True(matrix.Rows.Single(row => row.ModuleId == page.Id).IsDisabledByParent);
        Assert.False(matrix.Rows.Single(row => row.ModuleId == page.Id).IsModuleActive);
        var rows = matrix.Rows.Select(row => new AccessRightPostedRow { ModuleId = row.ModuleId, CanView = true }).ToList();
        Assert.True((await matrixService.SaveAsync(role.Id, rows, 1, true)).Succeeded);
        var grant = await db.RoleModulePermissions.AsNoTracking().SingleAsync(p => p.ModuleId == archivedPage.Id && p.RoleId == role.Id);
        Assert.True(grant.CanView && grant.CanCreate && grant.CanEdit && grant.CanDelete && grant.CanApprove && grant.CanExport && grant.CanViewSensitive);
    }

    [Fact]
    public async Task ViewOnlyModuleSetupAccessCannotArchiveRestoreOrEditAndFiltersRemainUsable()
    {
        await using var db = fixture.NewContext();
        var role = new Role { RoleCode = "TEST_" + Guid.NewGuid().ToString("N"), RoleName = "Read only setup", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.Add(role); var setup = NewModule(route: "module-setup"); var target = NewModule();
        db.Modules.AddRange(setup, target); await db.SaveChangesAsync();
        var userId = await fixture.AddUserAsync(Guid.NewGuid() + "@test.local");
        db.UserRoles.Add(new UserRole { UserId = userId, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) });
        db.RoleModulePermissions.Add(new RoleModulePermission { RoleId = role.Id, ModuleId = setup.Id, CompanyId = 1, CanView = true });
        await db.SaveChangesAsync();
        var http = Context(userId, role.RoleCode); var signal = new NavigationCacheSignal();
        using var cache = new MemoryCache(new MemoryCacheOptions()); var catalog = new RoleDashboardCatalog();
        var nav = new NavigationPermissionService(db, catalog, cache, signal,
            Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0, BypassRoleCodes = [] }),
            NullLogger<NavigationPermissionService>.Instance, http);
        var service = Service(db, signal); var slug = catalog.FindByRoleCode(role.RoleCode)!.Slug;
        var model = new ModuleSetupModel(service, nav, new RoleDashboardResolver(catalog))
        { PageContext = new PageContext { HttpContext = http.HttpContext! } };
        Assert.IsType<PageResult>(await model.OnGetAsync(slug, default));
        Assert.False(model.CanArchive); Assert.False(model.CanEdit);
        Assert.IsType<ForbidResult>(await model.OnPostArchiveAsync(slug, target.Id, Version(target), false, null, default));
        Assert.IsType<ForbidResult>(await model.OnPostRestoreAsync(slug, target.Id, Version(target), false, false, null, default));
        Assert.Null((await db.Modules.AsNoTracking().SingleAsync(m => m.Id == target.Id)).DeletedAt);
        var targetVersion = Version(await db.Modules.AsNoTracking().SingleAsync(m => m.Id == target.Id));
        Assert.True((await service.ArchiveAsync(target.Id, targetVersion, 1, true, false, null, true)).Succeeded);
        model.Status = "active";
        Assert.IsType<PageResult>(await model.OnGetAsync(slug, default));
        Assert.DoesNotContain(model.Tree, n => n.Id == target.Id);
        model.Status = "archived"; model.SelectedId = target.Id;
        Assert.IsType<PageResult>(await model.OnGetAsync(slug, default));
        Assert.Contains(model.Tree, n => n.Id == target.Id && n.IsArchived);
        Assert.True(model.Selected!.IsArchived);
    }

    [Fact]
    public async Task ReorderingAndMovingNormalizeLegacyDuplicateSortNumbers()
    {
        await using var db = fixture.NewContext();
        var root = NewModule(group: true); var destination = NewModule(group: true);
        db.Modules.AddRange(root, destination); await db.SaveChangesAsync();
        var first = NewModule(root.Id); var second = NewModule(root.Id); var group = NewModule(root.Id, group: true);
        var existing = NewModule(destination.Id);
        db.Modules.AddRange(first, second, group, existing); await db.SaveChangesAsync();
        var service = Service(db, new());
        Assert.True((await service.MoveAsync(second.Id, ModuleMoveDirection.Up, 1)).Succeeded);
        var ordered = await db.Modules.AsNoTracking().Where(m => m.ParentModuleId == root.Id).OrderBy(m => m.SortOrder).ToListAsync();
        Assert.Equal(second.Id, ordered[0].Id); Assert.Equal(group.Id, ordered[^1].Id);
        Assert.Equal(ordered.Count, ordered.Select(m => m.SortOrder).Distinct().Count());
        Assert.True((await service.MoveToParentAsync(first.Id, destination.Id, 1, true)).Succeeded);
        var destinationOrders = await db.Modules.Where(m => m.ParentModuleId == destination.Id).Select(m => m.SortOrder).ToListAsync();
        Assert.Equal(destinationOrders.Count, destinationOrders.Distinct().Count());
    }

    [Fact]
    public async Task SoleGroupWithFullAccessCannotUncheckAccessRightSetup()
    {
        await using var db = fixture.NewContext();
        var arModule = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "ACCESS_RIGHT_SETUP");
        if (arModule == null)
        {
            arModule = new Module
            {
                ModuleCode = "ACCESS_RIGHT_SETUP",
                ModuleName = "Access Right Setup",
                RouteSlug = "access-right-setup",
                WorkspaceScope = "SYSTEM",
                IsActive = true,
                SupportsEdit = true
            };
            db.Modules.Add(arModule);
            await db.SaveChangesAsync();
        }
        var role = new Role { RoleCode = "TEST_SOLE_" + Guid.NewGuid().ToString("N")[..8], RoleName = "Sole Role", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        db.RoleModulePermissions.Add(new RoleModulePermission
        {
            RoleId = role.Id,
            ModuleId = arModule.Id,
            CompanyId = null,
            CanView = true,
            CanEdit = true
        });
        await db.SaveChangesAsync();

        var http = Context();
        var signal = new NavigationCacheSignal();
        var matrixService = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), signal, new CurrentCompanyContext(http));

        var otherActiveRoles = await (
            from p in db.RoleModulePermissions
            join r in db.Roles on p.RoleId equals r.Id
            where r.Id != role.Id && r.IsActive && r.DeletedAt == null && p.ModuleId == arModule.Id && p.CompanyId == null && p.CanView && p.CanEdit
            select r
        ).ToListAsync();

        try
        {
            foreach (var r in otherActiveRoles) r.IsActive = false;
            await db.SaveChangesAsync();

            var soleMatrix = (await matrixService.GetMatrixAsync(role.Id))!;
            Assert.True(soleMatrix.HasSoleFullAccessRight);
            var arRow = soleMatrix.Rows.Single(r => r.ModuleId == arModule.Id);
            Assert.True(arRow.IsLockedSoleFullAccess);

            var uncheckView = new AccessRightPostedRow { ModuleId = arModule.Id, CanView = false, CanEdit = false };
            var result1 = await matrixService.SaveAsync(role.Id, [uncheckView], 1, true);
            Assert.False(result1.Succeeded);
            Assert.Contains("Cannot remove Access Right Setup from this group", result1.Message);

            var uncheckEdit = new AccessRightPostedRow { ModuleId = arModule.Id, CanView = true, CanEdit = false };
            var result2 = await matrixService.SaveAsync(role.Id, [uncheckEdit], 1, true);
            Assert.False(result2.Succeeded);
            Assert.Contains("Cannot remove Access Right Setup from this group", result2.Message);

            var keepBoth = new AccessRightPostedRow { ModuleId = arModule.Id, CanView = true, CanEdit = true };
            var result3 = await matrixService.SaveAsync(role.Id, [keepBoth], 1, true);
            Assert.True(result3.Succeeded);
        }
        finally
        {
            foreach (var r in otherActiveRoles) r.IsActive = true;
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task LastEligibleAdministratorCannotBeRemovedOrDeactivated()
    {
        await using var db = fixture.NewContext();
        var arModule = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "ACCESS_RIGHT_SETUP");
        if (arModule == null)
        {
            arModule = new Module
            {
                ModuleCode = "ACCESS_RIGHT_SETUP",
                ModuleName = "Access Right Setup",
                RouteSlug = "access-right-setup",
                WorkspaceScope = "SYSTEM",
                IsActive = true,
                SupportsEdit = true
            };
            db.Modules.Add(arModule);
            await db.SaveChangesAsync();
        }

        var role = new Role { RoleCode = "TEST_GUARD_" + Guid.NewGuid().ToString("N")[..8], RoleName = "Guard Role", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        db.RoleModulePermissions.Add(new RoleModulePermission
        {
            RoleId = role.Id,
            ModuleId = arModule.Id,
            CompanyId = null,
            CanView = true,
            CanEdit = true
        });
        await db.SaveChangesAsync();

        var adminUser1 = await fixture.AddUserAsync(Guid.NewGuid() + "@guard1.test");
        var adminUser2 = await fixture.AddUserAsync(Guid.NewGuid() + "@guard2.test");

        db.UserRoles.AddRange(
            new UserRole { UserId = adminUser1, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) },
            new UserRole { UserId = adminUser2, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) }
        );
        await db.SaveChangesAsync();

        var guard = new AdminLockoutGuard(db);

        var otherActiveRoles = await (
            from p in db.RoleModulePermissions
            join r in db.Roles on p.RoleId equals r.Id
            where r.Id != role.Id && r.IsActive && r.DeletedAt == null && p.ModuleId == arModule.Id && p.CompanyId == null && p.CanView && p.CanEdit
            select r
        ).ToListAsync();

        try
        {
            foreach (var r in otherActiveRoles) r.IsActive = false;
            await db.SaveChangesAsync();

            // When two admins exist, removing adminUser2 does not leave zero admins
            Assert.False(await guard.WouldRemoveLastEligibleAdminAsync(adminUser2, role.Id));

            // Now deactivate adminUser2 so only adminUser1 is active
            var u2 = await db.Users.SingleAsync(u => u.Id == adminUser2);
            u2.IsActive = false;
            await db.SaveChangesAsync();

            // adminUser1 is now the sole eligible admin
            Assert.Equal(1, await guard.GetEligibleAdminCountAsync());

            // Attempting to remove or lose adminUser1 must be flagged as removing the last admin
            Assert.True(await guard.WouldRemoveLastEligibleAdminAsync(adminUser1, role.Id));

            // Attempting to deactivate or delete the role must also be flagged as removing the last admin
            Assert.True(await guard.WouldGroupActionRemoveLastEligibleAdminAsync(role.Id));
        }
        finally
        {
            foreach (var r in otherActiveRoles) r.IsActive = true;
            await db.SaveChangesAsync();
        }
    }

    private sealed class FixedContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
