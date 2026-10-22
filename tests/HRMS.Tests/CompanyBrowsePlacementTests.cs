using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class CompanyBrowsePlacementTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Placement_moves_only_menu_metadata_preserves_editor_permissions_and_orders_both_links_inside_HR_Setup()
    {
        await using var db = fixture.NewContext();
        var system = new Module { ModuleCode = "SYSTEM", ModuleName = "System Setup", ModuleType = "GROUP" };
        db.Add(system); await db.SaveChangesAsync();
        var hr = new Module { ModuleCode = "HR_SETUP", ModuleName = "HR Setup", ModuleType = "GROUP", ParentModuleId = system.Id };
        db.Add(hr); await db.SaveChangesAsync();
        var master = new Module { ModuleCode = "COMPANY", ModuleName = "Company", ModuleType = "PAGE", RouteSlug = "company", ParentModuleId = hr.Id,
            WorkspaceScope = "SYSTEM", DataScope = "ORGANIZATION", SupportsCreate = true, SupportsEdit = true };
        var role = new Role { RoleCode = "HR_MANAGER", RoleName = "HR Manager", IsActive = true };
        db.AddRange(master, role); await db.SaveChangesAsync();
        var user = new UserAccount { Email = "placement@example.invalid", PasswordHash = "unused", IsActive = true };
        var company = new Company { CompanyCode = "LAYOUT", CompanyName = "Fictional placement company", IsActive = true };
        db.AddRange(user, company); await db.SaveChangesAsync();
        db.Add(new UserRole { UserId = user.Id, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1) });
        db.Add(new UserCompanyAccess { UserId = user.Id, CompanyId = company.Id });
        db.Add(new RoleModulePermission { RoleId = role.Id, ModuleId = master.Id, CanView = true, CanCreate = true, CanEdit = true });
        await db.SaveChangesAsync(); await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowsePages',@value=1;");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/129_CompanyBrowsePages.sql")));
        var directory = await db.Modules.SingleAsync(m => m.ModuleCode == CompanyBrowseAccess.DirectoryCode);
        db.Add(new RoleModulePermission { RoleId = role.Id, ModuleId = directory.Id, CanView = true }); await db.SaveChangesAsync();
        var grants = JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync());
        var members = JsonSerializer.Serialize(await db.UserCompanyAccesses.AsNoTracking().OrderBy(p => p.UserId).ToListAsync());
        var masterBefore = JsonSerializer.Serialize(await db.Modules.AsNoTracking().SingleAsync(m => m.Id == master.Id));
        var ids = await db.Modules.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/131_CompanyBrowseHrSetup.sql"));
        var denied = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql)); Assert.Equal(55920, denied.Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowseHrSetup',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql); await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/132_VerifyCompanyBrowseHrSetup.sql")));
        Assert.Equal(ids, await db.Modules.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync());
        Assert.Equal(masterBefore, JsonSerializer.Serialize(await db.Modules.AsNoTracking().SingleAsync(m => m.Id == master.Id)));
        Assert.Equal(grants, JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync()));
        Assert.Equal(members, JsonSerializer.Serialize(await db.UserCompanyAccesses.AsNoTracking().OrderBy(p => p.UserId).ToListAsync()));
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Role, role.RoleCode), new(CompanyClaims.CompanyId, company.Id.ToString())], "fixture"));
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var nav = new NavigationPermissionService(db, new RoleDashboardCatalog(), cache, new NavigationCacheSignal(), Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0, BypassRoleCodes = [] }), NullLogger<NavigationPermissionService>.Instance);
        var definition = await nav.GetDefinitionAsync(principal); Assert.NotNull(definition);
        var links = Assert.Single(definition.Groups).Items;
        var sectionIndex = links.ToList().FindIndex(i => i.IsSection && i.Title == "HR Setup");
        Assert.True(sectionIndex >= 0);
        Assert.Equal(CompanyBrowseAccess.MineSlug, links[sectionIndex + 1].Slug);
        Assert.Equal(CompanyBrowseAccess.DirectorySlug, links[sectionIndex + 2].Slug);
        Assert.DoesNotContain(links, i => i.Slug == "company");
        var masterAccess = await nav.GetModuleAccessAsync(principal, "company"); Assert.NotNull(masterAccess); Assert.True(masterAccess.CanCreate && masterAccess.CanEdit);
        await db.Modules.Where(m => m.Id == directory.Id).ExecuteUpdateAsync(m => m.SetProperty(x => x.WorkspaceScope, "COMPANY"));
        var collision = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql)); Assert.Equal(55925, collision.Number);
        Assert.Equal(grants, JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync()));
    }
}
