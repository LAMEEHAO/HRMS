using System.Security.Claims;
using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class CompanyBrowseTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed record Scenario(string Prefix, Company Home, Company Assigned, Company Other, Company Inactive,
        UserAccount Viewer, UserAccount Admin, Role ViewRole, Module Directory);
    private sealed class Context : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    private static ClaimsPrincipal Principal(Scenario s, bool viewer) => new(new ClaimsIdentity([
        new(ClaimTypes.NameIdentifier, (viewer ? s.Viewer.Id : s.Admin.Id).ToString()),
        new(ClaimTypes.Role, "SUPER_ADMIN"), new("employee_id", (viewer ? s.Viewer.EmployeeId : s.Admin.EmployeeId)!.Value.ToString()),
        .. CompanyClaims.Build(new(s.Home.Id, s.Home.CompanyCode, s.Home.CompanyName, true, true), true)], "Cookies"));

    private static async Task Register(HrmsDbContext db)
    {
        var first = !await db.Modules.AnyAsync(m => m.ModuleCode == CompanyBrowseAccess.DirectoryCode);
        if (!await db.Modules.AnyAsync(m => m.ModuleCode == "SYSTEM"))
        { db.Add(new Module { ModuleCode = "SYSTEM", ModuleName = "System Setup", ModuleType = "GROUP", IsActive = true }); await db.SaveChangesAsync(); }
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowsePages',@value=1;");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/129_CompanyBrowsePages.sql")));
        if (first)
        {
            var directory = await db.Modules.SingleAsync(m => m.ModuleCode == CompanyBrowseAccess.DirectoryCode);
            Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.ModuleId == directory.Id));
        }
    }
    private async Task<Scenario> Seed(HrmsDbContext db)
    {
        await Register(db); var prefix = "Browse-" + Guid.NewGuid().ToString("N")[..8];
        Company Company(string suffix, bool active = true) => new() { CompanyCode = prefix + suffix, CompanyName = prefix + " " + suffix, IsActive = active, Email = "never-expose-contact@example.invalid", RegistrationNumber = "NEVER_EXPOSE_REGISTRATION" };
        var home = Company("Home"); var assigned = Company("Assigned"); var other = Company("Other"); var inactive = Company("Inactive", false); var deleted = Company("Deleted"); deleted.DeletedAt = DateTimeOffset.UtcNow;
        db.AddRange(home, assigned, other, inactive, deleted); await db.SaveChangesAsync();
        var e1 = new Employee { CompanyId = home.Id, FullName = "Fictional directory viewer", IsActive = true };
        var e2 = new Employee { CompanyId = home.Id, FullName = "Fictional company admin", IsActive = true }; db.AddRange(e1, e2); await db.SaveChangesAsync();
        UserAccount User(long employee) => new() { EmployeeId = employee, Email = Guid.NewGuid().ToString("N") + "@example.invalid", PasswordHash = "unused", IsActive = true };
        var viewer = User(e1.Id); var admin = User(e2.Id); db.AddRange(viewer, admin); await db.SaveChangesAsync();
        var system = await db.Roles.SingleOrDefaultAsync(r => r.RoleCode == "SUPER_ADMIN");
        if (system == null) { system = new() { RoleCode = "SUPER_ADMIN", RoleName = "Super Admin", IsActive = true }; db.Add(system); await db.SaveChangesAsync(); }
        var viewRole = new Role { RoleCode = prefix + "_DIRECTORY", RoleName = "Directory viewers", IsActive = true }; db.Add(viewRole); await db.SaveChangesAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.AddRange(new UserRole { UserId = viewer.Id, RoleId = system.Id, ValidFrom = today.AddDays(-3) },
            new UserRole { UserId = admin.Id, RoleId = system.Id, ValidFrom = today.AddDays(-3) },
            new UserRole { UserId = viewer.Id, RoleId = viewRole.Id, ValidFrom = today.AddDays(-3) });
        db.UserCompanyAccesses.AddRange(new() { UserId = viewer.Id, CompanyId = assigned.Id }, new() { UserId = viewer.Id, CompanyId = inactive.Id },
            new() { UserId = viewer.Id, CompanyId = other.Id, ValidUntil = today.AddDays(-3) });
        var directory = await db.Modules.SingleAsync(m => m.ModuleCode == CompanyBrowseAccess.DirectoryCode);
        db.Add(new RoleModulePermission { ModuleId = directory.Id, RoleId = viewRole.Id, CanView = true });
        await db.SaveChangesAsync(); return new(prefix, home, assigned, other, inactive, viewer, admin, viewRole, directory);
    }
    private static (INavigationPermissionService Nav, CompanyBrowseAccess Access, CompanyBrowseService Browse, ICompanyContextService Companies, IHttpContextAccessor Http, NavigationCacheSignal Signal) Bundle(
        HrmsDbContext db, ClaimsPrincipal principal, IMemoryCache? cache = null, bool bypass = false)
    {
        var http = new Context { HttpContext = new DefaultHttpContext { User = principal } }; var scope = new CurrentCompanyContext(http); var clock = new CompanyTimeService(db, scope);
        var signal = new NavigationCacheSignal();
        var nav = new NavigationPermissionService(db, new RoleDashboardCatalog(), cache ?? new MemoryCache(new MemoryCacheOptions()), signal,
            Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 60, BypassRoleCodes = bypass ? ["HR_MANAGER"] : [] }), NullLogger<NavigationPermissionService>.Instance, http, clock);
        var access = new CompanyBrowseAccess(db, nav, clock); var companies = new CompanyContextService(db, clock);
        return (nav, access, new(db, access, companies), companies, http, signal);
    }

    [Fact]
    public async Task Directory_requires_explicit_grant_even_for_system_accounts_and_cached_menus_cannot_cross_memberships()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); using var cache = new MemoryCache(new MemoryCacheOptions());
        var viewer = Bundle(db, Principal(s, true), cache); var admin = Bundle(db, Principal(s, false), cache);
        Assert.NotNull(await viewer.Nav.GetModuleAccessAsync(Principal(s, true), CompanyBrowseAccess.DirectorySlug));
        Assert.Null(await admin.Nav.GetModuleAccessAsync(Principal(s, false), CompanyBrowseAccess.DirectorySlug));
        Assert.True(await viewer.Access.CanViewDirectoryAsync(Principal(s, true))); Assert.False(await admin.Access.CanViewDirectoryAsync(Principal(s, false)));
        Assert.NotNull(await admin.Nav.GetModuleAccessAsync(Principal(s, false), CompanyBrowseAccess.MineSlug));
        var before = await db.UserCompanyAccesses.CountAsync();
        var global = await viewer.Browse.LoadAsync(Principal(s, true), true, s.Prefix, null, 1);
        Assert.Equal(4, global.Total); Assert.Contains(global.Rows, c => c.Id == s.Other.Id && !c.IsAssigned && !c.CanOpen);
        Assert.Contains(global.Rows, c => c.Id == s.Inactive.Id && c.IsAssigned && !c.CanOpen);
        var mine = await viewer.Browse.LoadAsync(Principal(s, true), false, null, null, 1);
        Assert.Equal(3, mine.Total); Assert.DoesNotContain(mine.Rows, c => c.Id == s.Other.Id);
        Assert.Equal(2, (await viewer.Companies.GetAllowedAsync(s.Viewer.Id)).Count);
        Assert.Equal(before, await db.UserCompanyAccesses.CountAsync());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.Browse.LoadAsync(Principal(s, false), true, null, null, 1));
        // Disable directly while the menu is cached; the live discovery guard still denies it.
        await db.Modules.Where(m => m.Id == s.Directory.Id).ExecuteUpdateAsync(m => m.SetProperty(x => x.IsActive, false));
        Assert.False(await viewer.Access.CanViewDirectoryAsync(Principal(s, true)));
        await db.Modules.Where(m => m.Id == s.Directory.Id).ExecuteUpdateAsync(m => m.SetProperty(x => x.IsActive, true));
        // Revoke in SQL without touching the navigation cache: data access must stop immediately.
        await db.RoleModulePermissions.Where(p => p.RoleId == s.ViewRole.Id && p.ModuleId == s.Directory.Id).ExecuteDeleteAsync();
        Assert.False(await viewer.Access.CanViewDirectoryAsync(Principal(s, true)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => viewer.Browse.LoadAsync(Principal(s, true), true, null, null, 1));
    }

    [Fact]
    public async Task Directory_permission_cannot_be_inferred_from_role_claim_company_grant_or_navigation_bypass()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var principal = Principal(s, false);
        var identity = (ClaimsIdentity)principal.Identity!; identity.RemoveClaim(identity.FindFirst(ClaimTypes.Role)!); identity.AddClaim(new(ClaimTypes.Role, "HR_MANAGER"));
        var role = new Role { RoleCode = s.Prefix + "_BYPASS", RoleName = "Bypass fixture", IsActive = true }; db.Add(role); await db.SaveChangesAsync();
        await db.UserRoles.Where(r => r.UserId == s.Admin.Id).ExecuteDeleteAsync();
        db.Add(new UserRole { UserId = s.Admin.Id, RoleId = role.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3) });
        db.Add(new RoleModulePermission { RoleId = role.Id, ModuleId = s.Directory.Id, CompanyId = s.Home.Id, CanView = true }); await db.SaveChangesAsync();
        var services = Bundle(db, principal, bypass: true);
        Assert.Null(await services.Nav.GetModuleAccessAsync(principal, CompanyBrowseAccess.DirectorySlug));
        Assert.False(await services.Access.CanViewDirectoryAsync(principal));
        await db.UserRoles.Where(r => r.UserId == s.Admin.Id).ExecuteDeleteAsync();
        services.Http.HttpContext!.Items.Clear();
        Assert.Null(await services.Nav.GetModuleAccessAsync(principal, CompanyBrowseAccess.MineSlug));
        Assert.False(await services.Access.CanViewDirectoryAsync(principal));
    }

    [Fact]
    public async Task Browsing_is_paginated_and_inactive_or_locked_users_and_expired_memberships_are_denied()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var principal = Principal(s, true); var b = Bundle(db, principal);
        for (var i = 0; i < 30; i++) db.Add(new Company { CompanyCode = s.Prefix + i, CompanyName = s.Prefix + " Page " + i, IsActive = true });
        await db.SaveChangesAsync(); var first = await b.Browse.LoadAsync(principal, true, s.Prefix, "active", 1);
        var last = await b.Browse.LoadAsync(principal, true, s.Prefix, "active", int.MaxValue);
        Assert.Equal(33, first.Total); Assert.Equal(24, first.Rows.Count); Assert.Equal(2, last.Page); Assert.Equal(9, last.Rows.Count);
        Assert.Empty(first.Rows.Select(x => x.Id).Intersect(last.Rows.Select(x => x.Id)));
        s.Viewer.LockedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); Assert.False(await b.Access.CanViewDirectoryAsync(principal));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Browse.LoadAsync(principal, false, null, null, 1));
        s.Viewer.LockedAt = null; s.Viewer.IsActive = false; await db.SaveChangesAsync(); Assert.False(await b.Access.CanViewDirectoryAsync(principal));
        s.Viewer.IsActive = true; await db.SaveChangesAsync();
        await db.UserRoles.Where(r => r.UserId == s.Viewer.Id && r.RoleId == s.ViewRole.Id).ExecuteUpdateAsync(r => r.SetProperty(x => x.ValidUntil, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3)));
        Assert.False(await b.Access.CanViewDirectoryAsync(principal));
    }

    [Fact]
    public async Task Directory_logo_access_does_not_unlock_employee_photos_and_revocation_blocks_company_logos()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db); var principal = Principal(s, true); var b = Bundle(db, principal);
        var keys = new EphemeralDataProtectionProvider(); var logo = Guid.NewGuid(); var photo = Guid.NewGuid(); var bytes = new byte[] { 1, 2, 3 };
        var employee = new Employee { CompanyId = s.Other.Id, FullName = "Private employee", IsActive = true, PhotoUrl = ProfileImageService.Url(photo) }; db.Add(employee); await db.SaveChangesAsync();
        s.Other.LogoUrl = ProfileImageService.Url(logo);
        db.AddRange(new ProfileImage { Id = logo, CompanyId = s.Other.Id, Kind = "COMPANY", Content = keys.CreateProtector("HRMS.ProfileImages.v1", logo.ToString("N")).Protect(bytes) },
            new ProfileImage { Id = photo, CompanyId = s.Other.Id, EmployeeId = employee.Id, Kind = "EMPLOYEE", Content = keys.CreateProtector("HRMS.ProfileImages.v1", photo.ToString("N")).Protect(bytes) }); await db.SaveChangesAsync();
        var images = new ProfileImageService(db, b.Nav, b.Companies, keys, b.Http, b.Access);
        Assert.Equal(bytes, await images.ReadAsync(principal, logo, default)); Assert.Null(await images.ReadAsync(principal, photo, default));
        await db.RoleModulePermissions.Where(p => p.RoleId == s.ViewRole.Id && p.ModuleId == s.Directory.Id).ExecuteDeleteAsync();
        Assert.Null(await images.ReadAsync(principal, logo, default));
        Assert.Equal(2, (await b.Companies.GetAllowedAsync(s.Viewer.Id)).Count);
    }

    [Fact]
    public async Task Migration_is_approved_additive_idempotent_and_preserves_all_existing_permissions_and_assignments()
    {
        await using var db = fixture.NewContext(); var s = await Seed(db);
        var grants = JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync());
        var assignments = JsonSerializer.Serialize(await db.UserCompanyAccesses.AsNoTracking().OrderBy(p => p.UserId).ThenBy(p => p.CompanyId).ToListAsync());
        var roles = await db.UserRoles.CountAsync(); var users = await db.Users.CountAsync(); var employees = await db.Employees.CountAsync(); var audit = await db.AuditLogs.CountAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/129_CompanyBrowsePages.sql"));
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowsePages',@value=NULL;");
        var denied = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql)); Assert.Equal(55900, denied.Number);
        await Register(db); await Register(db);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/130_VerifyCompanyBrowsePages.sql")));
        Assert.Equal(grants, JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync()));
        Assert.Equal(assignments, JsonSerializer.Serialize(await db.UserCompanyAccesses.AsNoTracking().OrderBy(p => p.UserId).ThenBy(p => p.CompanyId).ToListAsync()));
        Assert.Equal(roles, await db.UserRoles.CountAsync()); Assert.Equal(users, await db.Users.CountAsync()); Assert.Equal(employees, await db.Employees.CountAsync()); Assert.Equal(audit, await db.AuditLogs.CountAsync());
        Assert.Equal(2, await db.Modules.CountAsync(m => m.ModuleCode == CompanyBrowseAccess.DirectoryCode || m.ModuleCode == CompanyBrowseAccess.MineCode));
        s.Directory.SupportsEdit = true; await db.SaveChangesAsync();
        var conflict = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql)); Assert.Equal(55905, conflict.Number);
        s.Directory.SupportsEdit = false; await db.SaveChangesAsync();
    }
}
