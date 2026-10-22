using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class MenuEntryAccessTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Theory]
    [InlineData("EMPLOYEE", false, false, "COMPANY", false)]
    [InlineData("HR_MANAGER", false, true, "COMPANY", false)]
    [InlineData("HR_MANAGER", true, false, "COMPANY", false)]
    [InlineData("HR_MANAGER", true, true, "COMPANY", true)]
    [InlineData("MANAGER_SUPERVISOR", true, true, "TEAM", false)]
    [InlineData("EMPLOYEE", true, true, "SELF", false)]
    [InlineData("SUPER_ADMIN", false, false, "COMPANY", true)]
    [InlineData("SYSTEM_DEVELOPER", false, false, "COMPANY", true)]
    public async Task Creation_only_menu_matches_endpoint_capabilities_without_changing_saved_grants(
        string roleCode, bool create, bool sensitive, string scope, bool expected)
    {
        await using var db = fixture.NewContext(); var co = ModuleAuditTestSetup.Company(); db.Add(co); await db.SaveChangesAsync();
        var b = await ModuleAuditTestSetup.CreateAsync(db, co.Id);
        var group = await db.Roles.SingleAsync(r => r.Id == b.RoleId);
        // Each case has an isolated actor/company; reuse built-in groups when a preceding case registered one.
        var existing = await db.Roles.SingleOrDefaultAsync(r => r.RoleCode == roleCode);
        if (existing is null) { group.RoleCode = roleCode; await db.SaveChangesAsync(); }
        else
        {
            var membership = await db.UserRoles.SingleAsync(r => r.UserId == b.UserId);
            membership.RoleId = existing.Id; await db.SaveChangesAsync(); group = existing;
        }
        var module = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "ADD_EMPLOYEE");
        if (module is null)
        {
            module = new Module { ModuleCode = "ADD_EMPLOYEE", ModuleName = "Add Employee", RouteSlug = "add-employee", IsActive = true, SupportsCreate = true, IsSensitive = true };
            db.Add(module);
        }
        module.DataScope = scope;
        module.ParentModuleId = null;
        await db.SaveChangesAsync();
        var grant = new RoleModulePermission { CompanyId = co.Id, RoleId = group.Id, ModuleId = module.Id, CanView = true, CanCreate = create, CanViewSensitive = sensitive };
        db.Add(grant); await db.SaveChangesAsync();
        var context = new RequestContext();
        var services = ModuleAuditTestSetup.Services(db, b.UserId, group.Id, roleCode, co.Id, context);
        var employee = (await db.Users.SingleAsync(u => u.Id == b.UserId)).EmployeeId!.Value;
        ((ClaimsIdentity)services.User.Identity!).AddClaim(new("employee_id", employee.ToString()));
        context.HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = services.User };
        var access = await new AddEmployeeAccessService(services.Navigation).ResolveAsync(services.User, default);
        var definition = (await services.Navigation.GetDefinitionAsync(services.User))!;
        var menu = definition.TopLevelItems.Concat(definition.Groups.SelectMany(g => g.Items));
        Assert.Equal(expected, access.Allowed);
        Assert.Equal(expected, menu.Any(i => i.Slug == "add-employee"));
        var saved = await db.RoleModulePermissions.AsNoTracking().SingleAsync(p => p.Id == grant.Id);
        Assert.Equal(create, saved.CanCreate); Assert.Equal(sensitive, saved.CanViewSensitive);
        Assert.NotNull(await services.Navigation.GetModuleAccessAsync(services.User, "add-employee"));

        // The same policy must apply after Module Setup nests the creation page under a group.
        module.ParentModuleId = (await db.Modules.SingleAsync(m => m.ModuleCode == "EMPLOYEE")).Id;
        await db.SaveChangesAsync(); services.Signal.Invalidate();
        definition = (await services.Navigation.GetDefinitionAsync(services.User))!;
        Assert.Equal(expected, definition.Groups.SelectMany(g => g.Items).Any(i => i.Slug == "add-employee"));
    }

    private sealed class RequestContext : Microsoft.AspNetCore.Http.IHttpContextAccessor
    {
        public Microsoft.AspNetCore.Http.HttpContext? HttpContext { get; set; }
    }
}
