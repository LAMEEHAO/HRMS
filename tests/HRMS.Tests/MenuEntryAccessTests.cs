using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class MenuEntryAccessTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Theory]
    [InlineData(false, false, "COMPANY", false)]
    [InlineData(true, false, "COMPANY", false)]
    [InlineData(false, true, "COMPANY", false)]
    [InlineData(true, true, "COMPANY", true)]
    [InlineData(true, true, "TEAM", false)]
    [InlineData(true, true, "SELF", false)]
    [InlineData(true, true, "COMPANY", true, true)]
    [InlineData(true, false, "COMPANY", false, true)]
    public async Task Add_employee_requires_directory_view_and_create(
        bool canView, bool canCreate, string scope, bool expected, bool systemAccount = false)
    {
        await using var db = fixture.NewContext();
        var company = ModuleAuditTestSetup.Company();
        db.Add(company);
        await db.SaveChangesAsync();
        var actor = await ModuleAuditTestSetup.CreateAsync(db, company.Id, admin: systemAccount);
        var directory = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "EMPLOYEE_LIST");
        if (directory is null)
        {
            var parent = await db.Modules.SingleAsync(m => m.ModuleCode == "EMPLOYEE");
            directory = new Module
            {
                ModuleCode = "EMPLOYEE_LIST", ModuleName = "Employee List", RouteSlug = "employee-list",
                ParentModuleId = parent.Id, ModuleType = "PAGE", WorkspaceScope = "COMPANY", IsActive = true
            };
            db.Add(directory);
        }
        directory.DataScope = scope;
        directory.SupportsCreate = true;
        var legacy = await db.Modules.SingleOrDefaultAsync(m => m.ModuleCode == "ADD_EMPLOYEE");
        if (legacy is null)
        {
            legacy = new Module
            {
                ModuleCode = "ADD_EMPLOYEE", ModuleName = "Add Employee", RouteSlug = "add-employee",
                ModuleType = "PAGE", WorkspaceScope = "COMPANY", DataScope = "COMPANY",
                IsActive = true, SupportsCreate = true, IsSensitive = true
            };
            db.Add(legacy);
        }
        await db.SaveChangesAsync();

        var action = await db.ModuleActions.SingleOrDefaultAsync(a => a.ModuleId == directory.Id && a.ActionCode == "employees.add");
        if (action is null)
        {
            action = new ModuleAction { ModuleId = directory.Id, ActionCode = "employees.add", Label = "Add employee", IsActive = true };
            db.Add(action);
        }
        db.Add(new RoleModulePermission { CompanyId = company.Id, RoleId = actor.RoleId, ModuleId = directory.Id, CanView = canView, CanCreate = canCreate });
        db.Add(new RoleModulePermission { CompanyId = company.Id, RoleId = actor.RoleId, ModuleId = legacy.Id, CanView = true, CanCreate = true, CanViewSensitive = true });
        await db.SaveChangesAsync();
        db.Add(new RoleModuleActionPermission
        {
            CompanyId = company.Id, RoleId = actor.RoleId, ModuleActionId = action.Id, IsAllowed = true
        });
        await db.SaveChangesAsync();

        var employee = (await db.Users.SingleAsync(u => u.Id == actor.UserId)).EmployeeId!.Value;
        ((ClaimsIdentity)actor.User.Identity!).AddClaim(new("employee_id", employee.ToString()));

        actor.Http.HttpContext = new DefaultHttpContext { User = actor.User };
        var access = new AddEmployeeAccessService(actor.Navigation);
        Assert.Equal(expected, (await access.ResolveAsync(actor.User, default)).Allowed);
        if (expected)
        {
            var editor = new AccessRightSetupService(db, new HrmsAuditWriter(db, actor.Http), actor.Signal, new CurrentCompanyContext(actor.Http));
            foreach (var enabled in new[] { false, true })
            {
                var saved = await editor.SaveAsync(actor.RoleId,
                    [
                        new AccessRightPostedRow { ModuleId = directory.ParentModuleId!.Value, CanView = true },
                        new AccessRightPostedRow
                        {
                            ModuleId = directory.Id, CanView = true, CanCreate = enabled,
                            AllowedActionIds = [action.Id]
                        }
                    ],
                    actor.UserId, canEdit: true);
                Assert.True(saved.Succeeded, saved.Message);
                actor.Http.HttpContext = new DefaultHttpContext { User = actor.User };
                Assert.Equal(enabled, (await access.ResolveAsync(actor.User, default)).Allowed);
            }
        }

        var definition = (await actor.Navigation.GetDefinitionAsync(actor.User))!;
        var menu = definition.TopLevelItems.Concat(definition.Groups.SelectMany(g => g.Items));
        Assert.DoesNotContain(menu, i => i.Slug == "add-employee");
        Assert.True(ModuleCatalogPolicy.IsVisibleInSetup("EMPLOYEE_LIST"));
        Assert.False(ModuleCatalogPolicy.IsVisibleInSetup("ADD_EMPLOYEE"));
        Assert.False(ModuleCatalogPolicy.IsVisibleInSetup("EMPLOYEE_NEW_HIRE"));
    }
}

public sealed class AddEmployeeActionMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Migration_retires_only_the_redundant_action_and_keeps_saved_create_flags()
    {
        await using var db = fixture.NewContext();
        var directory = new Module { ModuleCode = "EMPLOYEE_LIST", WorkspaceScope = "COMPANY" };
        db.Add(directory);
        await db.SaveChangesAsync();
        db.AddRange(
            new ModuleAction { ModuleId = directory.Id, ActionCode = "employees.add", IsActive = true },
            new ModuleAction { ModuleId = directory.Id, ActionCode = "accounts.manage", IsActive = true },
            new RoleModulePermission { ModuleId = directory.Id, CompanyId = 1, RoleId = 1, CanView = true, CanCreate = true },
            new RoleModulePermission { ModuleId = directory.Id, CompanyId = 2, RoleId = 1, CanView = true });
        await db.SaveChangesAsync();

        var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/208_UseEmployeeListCreatePermission.sql"));
        await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(sql);
        db.ChangeTracker.Clear();

        Assert.False((await db.ModuleActions.SingleAsync(a => a.ActionCode == "employees.add")).IsActive);
        Assert.True((await db.ModuleActions.SingleAsync(a => a.ActionCode == "accounts.manage")).IsActive);
        Assert.True((await db.RoleModulePermissions.SingleAsync(p => p.CompanyId == 1)).CanCreate);
        Assert.False((await db.RoleModulePermissions.SingleAsync(p => p.CompanyId == 2)).CanCreate);
    }
}
