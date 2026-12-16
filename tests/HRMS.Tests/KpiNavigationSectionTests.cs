using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Kpi_navigation_sections_preserve_routes_and_grants_and_render_only_permitted_pages()
    {
        var s=await KpiSeed();var http=Http(s.HrUser,s.Company);await using var db=fixture.NewScopedContext(s.Company,http);
        ((System.Security.Claims.ClaimsIdentity)http.HttpContext!.User.Identity!).AddClaim(new("employee_id",s.Hr.ToString()));
        var grants=await db.RoleModulePermissions.CountAsync();var root=ModuleAuditNavigationMigrationTests.Root();
        var migration=await File.ReadAllTextAsync(Path.Combine(root,"Database/145_KpiNavigationSections.sql"));
        await db.Database.ExecuteSqlRawAsync(migration);await db.Database.ExecuteSqlRawAsync(migration);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root,"Database/146_VerifyKpiNavigationSections.sql")));
        Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());
        var definition=await Navigation(db,http).GetDefinitionAsync(http.HttpContext!.User);Assert.NotNull(definition);
        var items=definition!.Groups.Single(g=>g.Title=="KPI & Appraisal").Items;
        Assert.Contains(items,i=>i.IsSection&&i.Title=="Planning & Setup");
        Assert.Contains(items,i=>i.IsSection&&i.Title=="My Performance");
        Assert.Contains(items,i=>i.IsSection&&i.Title=="Team Reviews");
        Assert.DoesNotContain(items,i=>i.Slug=="appraisal-audit-trail"); // no audit grant was manufactured
        string[] combinedRoutes = ["self-assessment", "review-subordinates", "my-scorecard", "team-scorecards"];
        foreach (var slug in AppraisalAuthorization.Slugs.Except(combinedRoutes))
            Assert.Contains(items, item => !item.IsSection && item.Slug == slug);
        Assert.DoesNotContain(items, item => combinedRoutes.Contains(item.Slug));
        Assert.NotNull(await Navigation(db,http).GetModuleAccessAsync(http.HttpContext.User,"self-assessment"));
        Assert.NotNull(await Navigation(db,http).GetModuleAccessAsync(http.HttpContext.User,"review-subordinates"));
        var mainIds = await db.Modules.Where(m => m.RouteSlug == "my-appraisal" || m.RouteSlug == "team-appraisals").Select(m => m.Id).ToListAsync();
        await db.RoleModulePermissions.Where(p => p.CompanyId == s.Company && p.RoleId == s.Role && mainIds.Contains(p.ModuleId))
            .ExecuteUpdateAsync(update => update.SetProperty(p => p.CanView, false));
        http.HttpContext.Items.Clear(); // Start a new request after changing saved grants.
        var fallback = await Navigation(db,http).GetDefinitionAsync(http.HttpContext.User);
        var fallbackItems = fallback!.Groups.Single(g=>g.Title=="KPI & Appraisal").Items;
        Assert.Contains(fallbackItems, item => item.Slug == "self-assessment" && item.Title == "My Appraisal");
        var queue = Assert.Single(fallbackItems, item => AppraisalAuthorization.IsAssignedQueue(item.Slug));
        Assert.Equal("review-subordinates", queue.Slug);
        Assert.Equal("Assigned to Me", queue.Title);
        Assert.Equal(grants,await db.RoleModulePermissions.CountAsync());
    }
}
