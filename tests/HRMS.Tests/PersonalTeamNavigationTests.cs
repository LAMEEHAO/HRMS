using System.Text.Json;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Personal_team_move_preserves_grants_routes_scopes_and_task_access()
    {
        var s=await KpiSeed(); var http=Http(s.HrUser,s.Company);
        ((System.Security.Claims.ClaimsIdentity)http.HttpContext!.User.Identity!).AddClaim(new("employee_id",s.Hr.ToString()));
        await using var db=fixture.NewScopedContext(s.Company,http);
        async Task<string> Grants()=>JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(x=>x.Id).ToListAsync());
        async Task<string> Pages()=>JsonSerializer.Serialize(await db.Modules.AsNoTracking().Where(x=>x.ModuleType=="PAGE").OrderBy(x=>x.Id).Select(x=>new{x.Id,x.ModuleCode,x.ModuleName,x.RouteSlug,x.WorkspaceScope,x.DataScope,x.IsActive,x.DeletedAt,x.SupportsCreate,x.SupportsEdit,x.SupportsApprove,x.SupportsExport,x.SupportsDelete,x.IsSensitive}).ToListAsync());
        var grants=await Grants();var pages=await Pages();
        var sql=await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/192_PersonalTeamNavigation.sql"));
        await db.Database.OpenConnectionAsync();
        Assert.Equal(56921,(await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(sql))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApprovePersonalTeamNavigation',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql);await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(),"Database/193_VerifyPersonalTeamNavigation.sql")));
        Assert.Equal(grants,await Grants());Assert.Equal(pages,await Pages());
        db.ChangeTracker.Clear();
        var space=await db.Modules.SingleAsync(x=>x.ModuleCode=="MY_SPACE");var team=await db.Modules.SingleAsync(x=>x.ModuleCode=="MY_TEAM");
        Assert.Null(space.ParentModuleId);Assert.Null(team.ParentModuleId);
        var definition=await Navigation(db,http).GetDefinitionAsync(http.HttpContext.User);
        Assert.NotNull(definition);
        Assert.Contains(definition!.Groups,g=>g.ModuleCode=="MY_SPACE"&&g.IsWorkspace&&g.Items.Any(i=>i.Slug=="my-appraisal"));
        Assert.Contains(definition.Groups,g=>g.ModuleCode=="APPRAISAL"&&g.Items.Any(i=>i.Slug=="team-appraisals"));
        Assert.DoesNotContain(definition.Groups.SelectMany(g=>g.Items),i=>i.Slug is "my-scorecard" or "team-scorecards");
        Assert.NotNull(await Navigation(db,http).GetModuleAccessAsync(http.HttpContext.User,"my-scorecard"));
        Assert.NotNull(await Navigation(db,http).GetModuleAccessAsync(http.HttpContext.User,"team-scorecards"));
        Assert.NotNull(await Navigation(db,http).GetModuleAccessAsync(http.HttpContext.User,"self-assessment"));
        Assert.NotNull(await Navigation(db,http).GetModuleAccessAsync(http.HttpContext.User,"review-subordinates"));
        var newGroups=await db.Modules.Where(x=>x.ModuleCode=="MY_SPACE"||x.ModuleCode=="MY_TEAM"||x.ModuleCode.StartsWith("SPACE_")||x.ModuleCode.StartsWith("TEAM_")&&x.ModuleType=="GROUP").Select(x=>x.Id).ToListAsync();
        Assert.False(await db.RoleModulePermissions.AnyAsync(x=>newGroups.Contains(x.ModuleId)));
        var matrix = await new AccessRightSetupService(db, new HrmsAuditWriter(db,http), new NavigationCacheSignal(), new CurrentCompanyContext(http)).GetMatrixAsync(s.Role);
        Assert.NotNull(matrix);
        Assert.True(matrix!.Rows.Single(x=>x.ModuleCode=="MY_SPACE").Flags.CanView);
        Assert.True(matrix.Rows.Single(x=>x.ModuleCode=="SPACE_PERFORMANCE").Flags.CanView);
        Assert.True(matrix.Rows.Single(x=>x.ModuleCode=="MY_TEAM").Flags.CanView);
        Assert.Equal(grants,await Grants()); // Reading setup must not manufacture saved parent grants.
        var ownIds=await db.Modules.Where(x=>x.RouteSlug=="my-scorecard"||x.RouteSlug=="my-appraisal"||x.RouteSlug=="self-assessment").Select(x=>x.Id).ToListAsync();
        await db.RoleModulePermissions.Where(x=>x.RoleId==s.Role&&ownIds.Contains(x.ModuleId)).ExecuteDeleteAsync();
        http.HttpContext.Items.Clear(); // Permission revocation is observed on the next request.
        var revoked=await Navigation(db,http).GetDefinitionAsync(http.HttpContext.User);
        Assert.DoesNotContain(revoked!.Groups,g=>g.ModuleCode=="MY_SPACE");
        Assert.Contains(revoked.Groups,g=>g.ModuleCode=="APPRAISAL"&&g.Items.Any(i=>i.Slug=="team-appraisals"));
    }
}
