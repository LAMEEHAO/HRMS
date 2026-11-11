using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact] public async Task Setup_navigation_reuses_page_ids_routes_scopes_and_grants()
    {
        await DeployAsync();await using var db=fixture.NewScopedContext();
        var root=new Module{ModuleCode="SYSTEM",ModuleName="System Setup",ModuleType="GROUP",WorkspaceScope="SYSTEM",IsActive=true};db.Add(root);await db.SaveChangesAsync();
        var it=await db.Modules.SingleAsync(x=>x.ModuleCode=="IT_SETUP");it.ParentModuleId=root.Id;await db.SaveChangesAsync();
        var pages=await db.Modules.Where(x=>x.ModuleType=="PAGE").OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleCode,x.RouteSlug,x.WorkspaceScope,x.IsActive}).ToListAsync();
        var grants=await db.RoleModulePermissions.OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleId,x.RoleId,x.CompanyId,x.CanView,x.CanEdit}).ToListAsync();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/171_SystemSetupNavigation.sql"));
        await db.Database.OpenConnectionAsync();Assert.Equal(56911,(await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveSystemSetupNavigation',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/172_VerifySystemSetupNavigation.sql")));
        Assert.Equal(pages,await db.Modules.Where(x=>x.ModuleType=="PAGE").OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleCode,x.RouteSlug,x.WorkspaceScope,x.IsActive}).ToListAsync());
        Assert.Equal(grants,await db.RoleModulePermissions.OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleId,x.RoleId,x.CompanyId,x.CanView,x.CanEdit}).ToListAsync());
        Assert.Equal("Modules",await db.Modules.Where(x=>x.ModuleCode=="MODULE_SETUP").Select(x=>x.ModuleName).SingleAsync());
        Assert.Equal("Company",SystemSetupMenuHints.Scope("company-access-setup"));
    }
}
