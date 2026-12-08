using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Pages;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HRMS.Tests;

public sealed class AppearancePermissionTests
{
    [Fact]
    public async Task Appearance_posts_require_the_active_company()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new(ClaimTypes.NameIdentifier, "12"), new(CompanyClaims.CompanyId, "1"), new(ClaimTypes.Role, "EMPLOYEE")],
                "fixture"))
        };
        // A mismatched company must fail before reaching the preference store.
        var page = new AppearanceModel(null!) { PageContext = new PageContext { HttpContext = context } };

        var wrongCompany = Assert.IsType<JsonResult>(await page.OnPostAsync("dark", 2, default));
        Assert.Equal(StatusCodes.Status409Conflict, wrongCompany.StatusCode);
    }
}

public sealed partial class CompanyScopedAuthorizationTests
{
    [Fact]
    public async Task Appearance_preferences_are_company_scoped_and_require_an_explicit_grant()
    {
        var scenario = await SeedAsync();
        var http = Http(scenario.User, scenario.Company);
        await using var db = fixture.NewScopedContext(scenario.Company, http);
        var module = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "MY_PROFILE");
        if (module is null)
        {
            module = new Module
            {
                ModuleCode = "MY_PROFILE", ModuleName = "My Profile", RouteSlug = "my-profile",
                ModuleType = "PAGE", DataScope = "SELF", WorkspaceScope = "COMPANY", IsActive = true
            };
            db.Modules.Add(module);
            await db.SaveChangesAsync();
        }
        var migration = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/214_CompanyAppearance.sql"));
        await db.Database.ExecuteSqlRawAsync(migration);
        await db.Database.ExecuteSqlRawAsync(migration);

        var service = new AppearanceService(db, new CompanyTimeService(db, new CurrentCompanyContext(http)),
            NullLogger<AppearanceService>.Instance);
        var user = http.HttpContext!.User;
        var oldDeveloperIdentity = new ClaimsIdentity(user.Identity!);
        oldDeveloperIdentity.AddClaim(new Claim(ClaimTypes.Role, "SYSTEM_DEVELOPER"));
        http.HttpContext.User = new ClaimsPrincipal(oldDeveloperIdentity);
        var page = new AppearanceModel(service) { PageContext = new PageContext { HttpContext = http.HttpContext } };
        var defaultUpdate = Assert.IsType<JsonResult>(await page.OnPostCompanyDefaultAsync("dark", scenario.Company, default));
        Assert.Equal(StatusCodes.Status403Forbidden, defaultUpdate.StatusCode);
        http.HttpContext.User = user;
        Assert.False((await service.GetAsync(user, default)).CanChange);

        var action = await db.ModuleActions.SingleAsync(a => a.ActionCode == AppearanceService.ChangeAction);
        db.RoleModulePermissions.Add(new RoleModulePermission
        {
            CompanyId = scenario.Company, RoleId = scenario.Role, ModuleId = module.Id, CanView = true
        });
        var grant = new RoleModuleActionPermission
        {
            CompanyId = scenario.Company, RoleId = scenario.Role, ModuleActionId = action.Id, IsAllowed = true
        };
        db.RoleModuleActionPermissions.Add(grant);
        await db.SaveChangesAsync();

        Assert.True(await service.SaveAsync(scenario.Company, null, "system", default));
        Assert.Equal("system", (await service.GetAsync(user, default)).Mode);
        Assert.True(await service.SaveAsync(scenario.Company, scenario.User, "dark", default));
        Assert.Equal(new AppearanceState("dark", "system", true, true), await service.GetAsync(user, default));

        var otherUserContext = Http(scenario.User, scenario.OtherCompany);
        await using var otherDb = fixture.NewScopedContext(scenario.OtherCompany, otherUserContext);
        var otherService = new AppearanceService(otherDb, new CompanyTimeService(otherDb, new CurrentCompanyContext(otherUserContext)),
            NullLogger<AppearanceService>.Instance);
        Assert.Equal(new AppearanceState("light", "light", false, false), await otherService.GetAsync(otherUserContext.HttpContext!.User, default));

        grant.IsAllowed = false;
        await db.SaveChangesAsync();
        Assert.Equal(new AppearanceState("system", "system", false, false), await service.GetAsync(user, default));

        grant.IsAllowed = true;
        await db.SaveChangesAsync();
        Assert.True(await service.SaveAsync(scenario.Company, scenario.User, AppearanceState.Company, default));
        Assert.Equal(new AppearanceState("system", "system", false, true), await service.GetAsync(user, default));
    }
}
