using Microsoft.AspNetCore.Http;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed partial class EmployeeImportTests
{
    [Fact]
    public async Task Real_company_authorization_rechecks_saved_grants_and_writes_login_membership_to_current_company_only()
    {
        var isolated = new SqlServerFixture(); await isolated.InitializeAsync();
        try
        {
            Seed s; long moduleId;
            await using (var seedDb = isolated.NewContext())
            {
                s = await SeedAsync(seedDb);
                var parent = new Module { ModuleCode = "IT_SETUP", ModuleName = "IT setup", ModuleType = "GROUP", WorkspaceScope = "SYSTEM", IsActive = true };
                seedDb.Add(parent); await seedDb.SaveChangesAsync();
                var module = new Module { ModuleCode = "ADD_EMPLOYEE", ModuleName = "Add employee", RouteSlug = "add-employee", ParentModuleId = parent.Id, ModuleType = "PAGE", WorkspaceScope = "COMPANY", DataScope = "COMPANY", IsActive = true, IsSensitive = true, SupportsCreate = true };
                seedDb.Add(module); await seedDb.SaveChangesAsync(); moduleId = module.Id;
                seedDb.Add(new UserRole { UserId = s.Actor, RoleId = s.Group, IsPrimary = true, ValidFrom = new(2020, 1, 1) });
                seedDb.Add(new RoleModulePermission { CompanyId = s.Company, RoleId = s.Group, ModuleId = module.Id, CanView = true, CanCreate = true, CanViewSensitive = true }); await seedDb.SaveChangesAsync();
                await seedDb.Database.OpenConnectionAsync();
                await seedDb.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyScopedAuthorization',@value=1;");
                await seedDb.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/135_CompanyScopedAuthorization.sql")));
            }
            await using var legacy = isolated.NewContext(); var request = Services(legacy, s).Http;
            await using var db = isolated.NewScopedContext(s.Company, request);
            var nav = new NavigationPermissionService(db, new RoleDashboardCatalog(), new MemoryCache(new MemoryCacheOptions()), new NavigationCacheSignal(), Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0 }), NullLogger<NavigationPermissionService>.Instance, request, new CompanyTimeService(db, new CurrentCompanyContext(request)));
            var b = Services(db, s, actualNavigation: nav); var row = Row(s); row[31] = Guid.NewGuid() + "@example.invalid"; row[32] = (await db.Roles.SingleAsync(x => x.Id == s.Group)).RoleCode;
            var id = await Upload(b, row); var preview = await b.Service.PreviewAsync(id, default); Assert.True(preview.CanConfirm);
            await db.RoleModulePermissions.Where(x => x.ModuleId == moduleId && x.CompanyId == s.Company).ExecuteUpdateAsync(x => x.SetProperty(p => p.CanViewSensitive, false));
            // Confirmation is a new HTTP request, not another operation in the preview request.
            request.HttpContext = new DefaultHttpContext { User = request.HttpContext!.User };
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => b.Service.ConfirmAsync(id, Version(preview), true, default));
            await db.RoleModulePermissions.Where(x => x.ModuleId == moduleId && x.CompanyId == s.Company).ExecuteUpdateAsync(x => x.SetProperty(p => p.CanViewSensitive, true));
            request.HttpContext = new DefaultHttpContext { User = request.HttpContext!.User };
            var result = Assert.Single(await b.Service.ConfirmAsync(id, Version(preview), true, default)); Assert.NotNull(result.UserId);
            var membership = Assert.Single(await db.UserRoles.IgnoreQueryFilters().Where(x => x.UserId == result.UserId).ToListAsync()); Assert.Equal(s.Company, membership.CompanyId); Assert.Equal(s.Group, membership.RoleId);
            Assert.False(await db.PlatformUserRoles.AnyAsync(x => x.UserId == result.UserId));
            Assert.False(await legacy.UserRoles.AnyAsync(x => x.UserId == result.UserId)); // legacy membership history was not rewritten
        }
        finally { await isolated.DisposeAsync(); }
    }
}
