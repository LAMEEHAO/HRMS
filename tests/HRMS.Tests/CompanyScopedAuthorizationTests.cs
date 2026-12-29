using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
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

public sealed partial class CompanyScopedAuthorizationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(null)).DateTime);
    private async Task DeployAsync()
    {
        await using var db = fixture.NewContext();
        if (await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.company_authorization_migrations','U') IS NULL THEN 0 ELSE 1 END AS Value").SingleAsync() == 1) return;
        var parent = new Module { ModuleCode = "IT_SETUP", ModuleName = "IT Setup", ModuleType = "GROUP", WorkspaceScope = "SYSTEM", IsActive = true };
        db.Add(parent); await db.SaveChangesAsync();
        var originals = new[] { ("ACCESS_RIGHT_SETUP", "access-right-setup"), ("USER_ACCESS_GROUP_SETUP", "user-access-group-setup"),
            ("COMPANY_ACCESS_SETUP", "company-access-setup"), ("SYSTEM_PARAMETER_SETUP", "system-parameter-setup"),
            ("MODULE_SETUP", "module-setup"), ("USER_GROUP_SETUP", "user-group-setup"), ("COMPANY", "company"), ("EMAIL_TEMPLATES", "email-templates"),
            ("EMPLOYEE_LIST", "employee-list") };
        foreach (var (code, slug) in originals) db.Add(new Module { ModuleCode = code, ModuleName = code, RouteSlug = slug, ModuleType = "PAGE",
            WorkspaceScope = code == "EMPLOYEE_LIST" ? "COMPANY" : "SYSTEM", DataScope = "COMPANY", ParentModuleId = parent.Id, IsActive = true, SupportsCreate = true, SupportsEdit = true, SupportsDelete = true });
        var role = new Role { RoleCode = "SYSTEM_DEVELOPER", RoleName = "Existing administrator", IsActive = true };
        var co = Company("BASE"); db.AddRange(role, co); await db.SaveChangesAsync();
        var employee = new Employee { CompanyId = co.Id, FullName = "Fictional migration employee", EmployeeNo = "PREVIEW", IsActive = true };
        db.Add(employee); await db.SaveChangesAsync();
        var user = new UserAccount { Email = "migration@example.invalid", PasswordHash = "not-a-password", EmployeeId = employee.Id, IsActive = true };
        var archived = new UserAccount { Email = "archived@example.invalid", PasswordHash = "not-a-password", IsActive = false, DeletedAt = DateTimeOffset.UtcNow };
        db.AddRange(user, archived); await db.SaveChangesAsync();
        db.AddRange(new UserRole { UserId = user.Id, RoleId = role.Id, IsPrimary = true, ValidFrom = Today.AddDays(-3) },
            new UserRole { UserId = archived.Id, RoleId = role.Id, IsPrimary = true, ValidFrom = Today.AddDays(-3) });
        foreach (var module in await db.Modules.Where(m => m.ModuleType == "PAGE").ToListAsync())
            db.Add(new RoleModulePermission { RoleId = role.Id, ModuleId = module.Id, CanView = true, CanEdit = true, CanCreate = true });
        // A dormant grant on a SYSTEM module must not become active after conversion.
        var dormant = new Role { RoleCode = "DORMANT", RoleName = "Dormant legacy grants", IsActive = true }; db.Add(dormant); await db.SaveChangesAsync();
        db.Add(new RoleModulePermission { RoleId = dormant.Id, ModuleId = (await db.Modules.SingleAsync(m => m.ModuleCode == "ACCESS_RIGHT_SETUP")).Id, CompanyId = co.Id, CanView = true, CanEdit = true });
        await db.SaveChangesAsync(); await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyScopedAuthorization',@value=1;");
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/135_CompanyScopedAuthorization.sql")));
    }

    private static Company Company(string prefix) => new() { CompanyCode = prefix + Guid.NewGuid().ToString("N")[..6], CompanyName = "Fictional scoped company", IsActive = true, Timezone = "Asia/Kuala_Lumpur" };
    private sealed record Scenario(long Company, long OtherCompany, long User, long Role, long OtherRole, long Module);
    private async Task<Scenario> SeedAsync()
    {
        await DeployAsync();
        await using var db = fixture.NewScopedContext();
        var a = Company("A"); var b = Company("B"); var r = new Role { RoleCode = "R_" + Guid.NewGuid().ToString("N"), RoleName = "Company reviewers", IsActive = true };
        var s = new Role { RoleCode = "S_" + Guid.NewGuid().ToString("N"), RoleName = "Company viewers", IsActive = true };
        var m = new Module { ModuleCode = "BUSINESS_" + Guid.NewGuid().ToString("N"), RouteSlug = "business-" + Guid.NewGuid().ToString("N"),
            ModuleName = "Scoped business page", WorkspaceScope = "COMPANY", ModuleType = "PAGE", IsActive = true, SupportsEdit = true };
        db.AddRange(a, b, r, s, m); await db.SaveChangesAsync();
        var e = new Employee { CompanyId = a.Id, FullName = "Synthetic tenant tester", EmployeeNo = Guid.NewGuid().ToString("N"), IsActive = true };
        db.Add(e); await db.SaveChangesAsync();
        var u = new UserAccount { Email = Guid.NewGuid() + "@example.invalid", PasswordHash = "test-only", IsActive = true, EmployeeId = e.Id };
        db.Add(u); await db.SaveChangesAsync();
        db.Add(new UserCompanyAccess { UserId = u.Id, CompanyId = b.Id, ValidFrom = Today.AddDays(-2) });
        db.AddRange(new UserRole { UserId = u.Id, RoleId = r.Id, CompanyId = a.Id, ValidFrom = Today.AddDays(-1), IsPrimary = true },
            new UserRole { UserId = u.Id, RoleId = s.Id, CompanyId = b.Id, ValidFrom = Today.AddDays(-1), IsPrimary = true });
        db.AddRange(new RoleModulePermission { RoleId = r.Id, ModuleId = m.Id, CompanyId = a.Id, CanView = true, CanEdit = true },
            new RoleModulePermission { RoleId = s.Id, ModuleId = m.Id, CompanyId = b.Id, CanView = true });
        await db.SaveChangesAsync(); return new(a.Id, b.Id, u.Id, r.Id, s.Id, m.Id);
    }
    private static IHttpContextAccessor Http(long user, long company) => new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, user.ToString()), new(ClaimTypes.Role, "SYSTEM_DEVELOPER"), new(CompanyClaims.CompanyId, company.ToString())], "fixture")) } };
    private static NavigationPermissionService Navigation(HrmsDbContext db, IHttpContextAccessor http) => new(db, new RoleDashboardCatalog(), new MemoryCache(new MemoryCacheOptions()),
        new NavigationCacheSignal(), Options.Create(new NavigationOptions { CacheSeconds = 0 }), NullLogger<NavigationPermissionService>.Instance, http, new CompanyTimeService(db, new CurrentCompanyContext(http)));

    [Fact]
    public async Task Migration_is_gated_idempotent_and_preserves_archived_legacy_assignments_without_activating_dormant_grants()
    {
        await DeployAsync(); await using var db = fixture.NewContext();
        var before = await db.UserRoles.AsNoTracking().OrderBy(r => r.Id).Select(r => new { r.Id, r.UserId, r.RoleId, r.ValidFrom, r.ValidUntil }).ToListAsync();
        var sql = await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/135_CompanyScopedAuthorization.sql"));
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyScopedAuthorization',@value=0;");
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Database.ExecuteSqlRawAsync(sql));
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyScopedAuthorization',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql); await db.Database.ExecuteSqlRawAsync(sql);
        var blocked = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Database.ExecuteSqlRawAsync("UPDATE dbo.user_roles SET is_primary=is_primary;"));
        Assert.Equal(56130, blocked.Number);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(before), System.Text.Json.JsonSerializer.Serialize(await db.UserRoles.AsNoTracking().OrderBy(r => r.Id).Select(r => new { r.Id, r.UserId, r.RoleId, r.ValidFrom, r.ValidUntil }).ToListAsync()));
        await using var scoped = fixture.NewScopedContext();
        var archived = await db.Users.SingleAsync(u => u.Email == "archived@example.invalid");
        Assert.False(await scoped.UserRoles.IgnoreQueryFilters().AnyAsync(r => r.UserId == archived.Id));
        Assert.False(await scoped.PlatformUserRoles.AnyAsync(r => r.UserId == archived.Id));
        var dormant = await db.Roles.SingleAsync(r => r.RoleCode == "DORMANT");
        var companyManager = await db.Modules.SingleAsync(m => m.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP");
        Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == dormant.Id && p.ModuleId == companyManager.Id));
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/136_VerifyCompanyScopedAuthorization.sql")));
    }

    [Fact]
    public async Task Same_user_has_independent_company_roles_permissions_and_no_role_name_bypass()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var nav = Navigation(db, http); var slug = (await db.Modules.SingleAsync(m => m.Id == s.Module)).RouteSlug!;
        Assert.True((await nav.GetModuleAccessAsync(http.HttpContext!.User, slug))!.CanEdit);
        Assert.False(await nav.IsSystemAccountAsync(http.HttpContext.User));
        Assert.Single(await db.UserRoles.Where(r => r.UserId == s.User).ToListAsync());
        ((ClaimsIdentity)http.HttpContext.User.Identity!).RemoveClaim(http.HttpContext.User.FindFirst(CompanyClaims.CompanyId)!);
        ((ClaimsIdentity)http.HttpContext.User.Identity!).AddClaim(new(CompanyClaims.CompanyId, s.OtherCompany.ToString()));
        db.AuthorizationCompanyId = s.OtherCompany;
        Assert.False((await nav.GetModuleAccessAsync(http.HttpContext.User, slug))!.CanEdit);
        Assert.Equal(s.OtherRole, (await db.UserRoles.SingleAsync(r => r.UserId == s.User)).RoleId);
        var global = await db.Modules.SingleAsync(m => m.ModuleCode == "MODULE_SETUP");
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, global.RouteSlug));
    }

    [Fact]
    public async Task Platform_membership_grants_only_saved_global_permissions_not_company_entry_or_business_access()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var existing = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
        db.PlatformUserRoles.Add(new PlatformUserRole { UserId = s.User, RoleId = existing.Id, ValidFrom = Today.AddDays(-1) }); await db.SaveChangesAsync();
        var nav = Navigation(db, http);
        Assert.NotNull(await nav.GetModuleAccessAsync(http.HttpContext!.User, "module-setup"));
        Assert.NotNull(await nav.GetModuleAccessAsync(http.HttpContext.User, "platform-access-rights"));
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, "access-right-setup"));
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, "user-access-group-setup"));
        Assert.False(await nav.IsSystemAccountAsync(http.HttpContext.User));
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, "unregistered-page"));
        var before = await db.UserCompanyAccesses.CountAsync(g => g.UserId == s.User);
        Assert.Equal(before, await db.UserCompanyAccesses.CountAsync(g => g.UserId == s.User));
        Assert.False((await nav.GetModuleAccessAsync(http.HttpContext.User, (await db.Modules.SingleAsync(m => m.Id == s.Module)).RouteSlug))!.IsSystemAccount);
    }

    [Fact]
    public async Task Active_company_filter_rejects_cross_company_writes_and_revoked_guest_company_membership()
    {
        var s = await SeedAsync(); await using var db = fixture.NewScopedContext(s.Company);
        db.UserRoles.Add(new UserRole { UserId = s.User, RoleId = s.Role, CompanyId = s.OtherCompany, ValidFrom = Today });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()); db.ChangeTracker.Clear();
        db.AuthorizationCompanyId = s.OtherCompany;
        Assert.True(await db.UserRoles.AnyAsync(r => r.UserId == s.User));
        var grant = await db.UserCompanyAccesses.SingleAsync(g => g.UserId == s.User && g.CompanyId == s.OtherCompany);
        grant.ValidUntil = Today.AddDays(-1); await db.SaveChangesAsync();
        Assert.False(await db.UserRoles.AnyAsync(r => r.UserId == s.User));
        Assert.True(await db.UserRoles.IgnoreQueryFilters().AnyAsync(r => r.UserId == s.User && r.CompanyId == s.OtherCompany));
    }

    [Fact]
    public async Task Company_editor_cannot_change_platform_grants_and_platform_editor_cannot_change_company_grants()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var company = new CurrentCompanyContext(http); var service = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), new NavigationCacheSignal(), company);
        var global = await db.Modules.SingleAsync(m => m.ModuleCode == "MODULE_SETUP");
        db.Add(new RoleModulePermission { RoleId = s.Role, ModuleId = global.Id, CanView = true, CanEdit = true }); await db.SaveChangesAsync();
        var result = await service.SaveAsync(s.Role, [new AccessRightPostedRow { ModuleId = global.Id, CanView = false }], s.User, true);
        Assert.True(result.Succeeded);
        Assert.True(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.ModuleId == global.Id && p.CompanyId == null && p.CanEdit));
        db.PlatformPermissionEditor = true;
        Assert.DoesNotContain((await service.GetMatrixAsync(s.Role))!.Rows, r => r.ModuleId == s.Module);
    }

    [Fact]
    public async Task A_new_global_module_creates_no_company_or_platform_permission_rows()
    {
        var s = await SeedAsync(); await using var db = fixture.NewScopedContext(s.Company);
        var count = await db.RoleModulePermissions.CountAsync();
        var module = new Module { ModuleCode = "UNGRANTED_" + Guid.NewGuid().ToString("N"), ModuleName = "Ungrantable by default", IsActive = true, WorkspaceScope = "COMPANY" };
        db.Add(module); await db.SaveChangesAsync();
        Assert.Equal(count, await db.RoleModulePermissions.CountAsync());
        Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.ModuleId == module.Id));
    }

    [Fact]
    public async Task Company_named_action_edits_preserve_dormant_global_and_other_company_rows()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var action = new ModuleAction { ModuleId = s.Module, ActionCode = "fixture.perform", Label = "Perform fixture task", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Add(action); await db.SaveChangesAsync();
        foreach (var company in new long?[] { null, s.Company, s.OtherCompany })
            db.Add(new RoleModuleActionPermission { RoleId = s.Role, ModuleActionId = action.Id, CompanyId = company, IsAllowed = true, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var service = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), new NavigationCacheSignal(), new CurrentCompanyContext(http));
        Assert.True((await service.SaveAsync(s.Role, [new AccessRightPostedRow { ModuleId = s.Module, CanView = true }], s.User, true)).Succeeded);
        Assert.False(await db.RoleModuleActionPermissions.AnyAsync(p => p.RoleId == s.Role && p.ModuleActionId == action.Id && p.CompanyId == s.Company));
        Assert.Equal(2, await db.RoleModuleActionPermissions.CountAsync(p => p.RoleId == s.Role && p.ModuleActionId == action.Id));
        var log = await db.AuditLogs.Where(a => a.CompanyId == s.Company && a.EntityType == "AccessRight" && a.EntityId == s.Role)
            .OrderByDescending(a => a.Id).FirstAsync();
        var entry = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, "Permission administrator", true);
        Assert.Equal(s.User, entry.UserId);
        Assert.Equal("Permission administrator", entry.ActorLabel);
        Assert.Equal(log.CreatedAt, entry.When);
        Assert.NotNull(entry.TargetLabel);
        Assert.Contains(entry.Changes, change => change.Field.EndsWith("fixture.perform")
            && change.Before == "Granted" && change.After == "No explicit grant");
        Assert.DoesNotContain(entry.Changes, change => change.Field == "companyId");
        var restricted = AuditTrailDisplay.Render(log, TimeZoneInfo.Utc, null, false);
        Assert.Empty(restricted.Changes);
        Assert.Null(restricted.TargetLabel);
    }

    [Fact]
    public async Task Company_lockout_counts_actual_eligible_people_and_does_not_count_other_company_admins()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var manager = await db.Modules.SingleAsync(m => m.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP");
        db.Add(new RoleModulePermission { RoleId = s.Role, ModuleId = manager.Id, CompanyId = s.Company, CanView = true, CanEdit = true });
        await db.SaveChangesAsync();
        var guard = new AdminLockoutGuard(db, new CompanyTimeService(db, new CurrentCompanyContext(http)));
        Assert.Equal(1, await guard.GetEligibleAdminCountAsync());
        Assert.True(await guard.WouldRemoveLastEligibleAdminAsync(s.User, s.Role));
        Assert.True(await guard.WouldGroupActionRemoveLastEligibleAdminAsync(s.Role));
        var service = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), new NavigationCacheSignal(), new CurrentCompanyContext(http), guard);
        Assert.False((await service.SaveAsync(s.Role, [], s.User, true)).Succeeded);
        Assert.True(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.ModuleId == manager.Id && p.CanEdit));
    }

    [Fact]
    public async Task Guest_users_are_visible_in_company_membership_management_but_not_as_home_company_accounts()
    {
        var s = await SeedAsync(); await using var db = fixture.NewScopedContext(s.OtherCompany);
        Assert.True(await db.EligibleCompanyUsers(s.OtherCompany).AnyAsync(u => u.Id == s.User));
        Assert.False(await db.Users.AnyAsync(u => u.Id == s.User && db.Employees.Any(e => e.Id == u.EmployeeId && e.CompanyId == s.OtherCompany)));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("copy")]
    public async Task New_company_initialization_is_atomic_and_copies_no_platform_grants_or_other_users(string choice)
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var globalRole = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
        db.Add(new PlatformUserRole { UserId = s.User, RoleId = globalRole.Id, ValidFrom = Today.AddDays(-1) });
        var setup = await db.Modules.SingleAsync(m => m.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP");
        db.Add(new RoleModulePermission { RoleId = s.Role, CompanyId = s.Company, ModuleId = setup.Id, CanView = true, CanEdit = true });
        await db.SaveChangesAsync();
        var nav = Navigation(db, http); var scope = new CurrentCompanyContext(http); var time = new CompanyTimeService(db, scope);
        var audit = new HrmsAuditWriter(db, http);
        var service = new CompanyAccessInitialization(db, nav, http, new CompanyContextService(db, time), time, audit, new NavigationCacheSignal());
        var sourceMembership = await db.UserRoles.SingleAsync(r => r.UserId == s.User && r.RoleId == s.Role);
        sourceMembership.ValidFrom = Today;
        await db.SaveChangesAsync();
        var created = Company("NEW"); created.Timezone = "Etc/GMT+12";
        var targetToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(created.Timezone)).DateTime);
        db.Add(created); db.Add(new UserCompanyAccess { UserId = s.User, Company = created, ValidFrom = targetToday });
        var platformCount = await db.PlatformUserRoles.CountAsync();
        Assert.True(await service.SaveAsync(created, s.User, choice, choice == "copy" ? s.Company : null, async ct => { await db.SaveChangesAsync(ct); }, default));
        Assert.Equal(platformCount, await db.PlatformUserRoles.CountAsync());
        var assignments = await db.UserRoles.IgnoreQueryFilters().Where(r => r.CompanyId == created.Id).ToListAsync();
        Assert.All(assignments, a => Assert.Equal(s.User, a.UserId));
        if (choice == "copy") Assert.Equal(Today > targetToday ? Today : targetToday, assignments.Single(a => a.RoleId == s.Role).ValidFrom);
        Assert.True(await db.RoleModulePermissions.AnyAsync(p => p.CompanyId == created.Id && p.ModuleId == setup.Id && p.CanEdit));
        Assert.Equal(choice == "copy", await db.RoleModulePermissions.AnyAsync(p => p.CompanyId == created.Id && p.ModuleId == s.Module));
        Assert.False(await db.SystemSettings.AnyAsync(p => p.CompanyId == created.Id && p.IsOverride));
        Assert.Contains(await db.AuditLogs.Where(a => a.EntityType == "Company" && a.EntityId == created.Id).ToListAsync(), a => a.UserId == s.User && a.MetadataJson!.Contains(choice));
    }

    [Fact]
    public async Task Copy_rejects_company_entry_without_configuration_authority_and_rolls_back_pending_company()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var globalRole = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
        db.Add(new PlatformUserRole { UserId = s.User, RoleId = globalRole.Id, ValidFrom = Today.AddDays(-1) }); await db.SaveChangesAsync();
        var scope = new CurrentCompanyContext(http); var time = new CompanyTimeService(db, scope);
        var service = new CompanyAccessInitialization(db, Navigation(db, http), http, new CompanyContextService(db, time), time, new HrmsAuditWriter(db, http), new NavigationCacheSignal());
        var created = Company("DENY"); db.Add(created);
        await Assert.ThrowsAsync<EmployeeRuleException>(() => service.SaveAsync(created, s.User, "copy", s.OtherCompany, async ct => { await db.SaveChangesAsync(ct); }, default));
        Assert.False(await db.Companies.AsNoTracking().AnyAsync(c => c.CompanyCode == created.CompanyCode));
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Global_and_company_parameters_have_independent_permissions_and_credential_action()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var parameter = await db.Modules.SingleAsync(m => m.ModuleCode == "SYSTEM_PARAMETER_COMPANY");
        db.Add(new RoleModulePermission { RoleId = s.Role, ModuleId = parameter.Id, CompanyId = s.Company, CanView = true, CanEdit = true }); await db.SaveChangesAsync();
        var nav = Navigation(db, http);
        Assert.True((await nav.GetModuleAccessAsync(http.HttpContext!.User, "system-parameter-company"))!.CanEdit);
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, "system-parameter-global"));
        var globalRole = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
        db.Add(new PlatformUserRole { UserId = s.User, RoleId = globalRole.Id, ValidFrom = Today.AddDays(-1) }); await db.SaveChangesAsync();
        var afterHttp = Http(s.User, s.Company);
        var navAfter = Navigation(db, afterHttp);
        var global = await navAfter.GetModuleAccessAsync(afterHttp.HttpContext!.User, "system-parameter-global");
        Assert.NotNull(global); Assert.True(global.CanEdit);
        Assert.False(global.CanDo("parameters.default-password"));
        Assert.False((await navAfter.GetModuleAccessAsync(afterHttp.HttpContext.User, "system-parameter-company"))!.CanDo("parameters.default-password"));
    }

    [Fact]
    public async Task Concurrent_company_permission_removals_leave_one_usable_administrator()
    {
        var s = await SeedAsync(); await using (var db = fixture.NewScopedContext(s.Company))
        {
            var manager = await db.Modules.SingleAsync(m => m.ModuleCode == "COMPANY_ACCESS_RIGHT_SETUP");
            db.AddRange(new RoleModulePermission { RoleId = s.Role, ModuleId = manager.Id, CompanyId = s.Company, CanView = true, CanEdit = true },
                new RoleModulePermission { RoleId = s.OtherRole, ModuleId = manager.Id, CompanyId = s.Company, CanView = true, CanEdit = true });
            db.Add(new UserRole { UserId = s.User, RoleId = s.OtherRole, CompanyId = s.Company, ValidFrom = Today.AddDays(-1) }); await db.SaveChangesAsync();
        }
        async Task<AccessRightSaveResult> Remove(long role)
        {
            var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
            return await new AccessRightSetupService(db, new HrmsAuditWriter(db, http), new NavigationCacheSignal(), new CurrentCompanyContext(http)).SaveAsync(role, [], s.User, true);
        }
        var results = await Task.WhenAll(Remove(s.Role), Remove(s.OtherRole));
        Assert.Single(results, r => r.Succeeded); Assert.Single(results, r => !r.Succeeded);
        await using var check = fixture.NewScopedContext(s.Company);
        Assert.Single((await ScopedAdministrationSafety.AdministratorsAsync(check, s.Company, default)).Select(a => a.UserId).Distinct());
    }

    [Fact]
    public async Task Disabled_or_locked_accounts_cannot_use_company_permissions_from_an_old_identity()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var nav = Navigation(db, http); var slug = (await db.Modules.SingleAsync(m => m.Id == s.Module)).RouteSlug!;
        var account = await db.Users.SingleAsync(u => u.Id == s.User);
        Assert.NotNull(await nav.GetModuleAccessAsync(http.HttpContext!.User, slug));
        account.LockedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        http.HttpContext.Items.Clear();
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, slug));
        account.LockedAt = null; account.IsActive = false; await db.SaveChangesAsync();
        http.HttpContext.Items.Clear();
        Assert.Null(await nav.GetModuleAccessAsync(http.HttpContext.User, slug));
    }

    [Fact]
    public async Task Disabling_a_login_hands_over_its_pending_approval_steps()
    {
        var scenario = await SeedAsync();
        var http = Http(scenario.User, scenario.Company);
        await using var db = fixture.NewScopedContext(scenario.Company, http);
        var module = await db.Modules.SingleAsync(m => m.ModuleCode == "EMPLOYEE_LIST");
        var action = await db.ModuleActions.SingleAsync(a => a.ModuleId == module.Id && a.ActionCode == "accounts.manage");
        db.Add(new RoleModulePermission { RoleId = scenario.Role, CompanyId = scenario.Company, ModuleId = module.Id, CanView = true, CanEdit = true });
        db.Add(new RoleModuleActionPermission { RoleId = scenario.Role, CompanyId = scenario.Company, ModuleActionId = action.Id, IsAllowed = true });

        var target = new Employee { CompanyId = scenario.Company, FullName = "Fictional approver", IsActive = true };
        db.Add(target);
        await db.SaveChangesAsync();
        var login = new UserAccount { EmployeeId = target.Id, Email = Guid.NewGuid() + "@example.invalid", PasswordHash = "unused", IsActive = true };
        db.Add(login);
        await db.SaveChangesAsync();
        var request = new ApprovalFlowRequest
        {
            CompanyId = scenario.Company, ProcessCode = ApprovalProcess.Leave, EntityId = target.Id, TotalLevels = 2,
            Steps =
            [
                new() { LevelOrder = 1, AssignedUserId = login.Id, Status = ApprovalStatuses.Pending },
                new() { LevelOrder = 2, AssignedUserId = login.Id, Status = ApprovalStatuses.Waiting }
            ]
        };
        db.Add(request);
        await db.SaveChangesAsync();

        var company = new CurrentCompanyContext(http);
        var accounts = new AccountAdministrationService(db, Navigation(db, http), company,
            new CompanyTimeService(db, company), new HrmsAuditWriter(db, http));
        await accounts.SetEnabledAsync(target.Id, false, http.HttpContext!.User, default);

        Assert.False((await db.Users.AsNoTracking().SingleAsync(u => u.Id == login.Id)).IsActive);
        Assert.True((await db.Employees.AsNoTracking().SingleAsync(e => e.Id == target.Id)).IsActive);
        var steps = await db.ApprovalFlowRequestSteps.AsNoTracking().Where(s => s.RequestId == request.Id).ToListAsync();
        Assert.Equal(2, steps.Count);
        Assert.All(steps, step =>
        {
            Assert.Null(step.AssignedUserId);
            Assert.True(step.IsFallback);
            Assert.Equal(ApprovalFlowService.FallbackRoleCode, step.RoleCode);
        });
    }

    [Fact]
    public async Task Login_account_administration_requires_an_explicit_company_action_not_a_role_name()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var module = await db.Modules.SingleAsync(m => m.ModuleCode == "EMPLOYEE_LIST");
        db.Add(new RoleModulePermission { RoleId = s.Role, CompanyId = s.Company, ModuleId = module.Id, CanView = true, CanEdit = true });
        await db.SaveChangesAsync();
        var company = new CurrentCompanyContext(http); var nav = Navigation(db, http);
        var service = new AccountAdministrationService(db, nav, company, new CompanyTimeService(db, company), new HrmsAuditWriter(db, http));
        Assert.False(await service.CanManageAsync(http.HttpContext!.User, default));
        var action = await db.ModuleActions.SingleAsync(a => a.ModuleId == module.Id && a.ActionCode == "accounts.manage");
        db.Add(new RoleModuleActionPermission { RoleId = s.Role, CompanyId = s.Company, ModuleActionId = action.Id, IsAllowed = true });
        await db.SaveChangesAsync();
        http.HttpContext.Items.Clear();
        Assert.True(await service.CanManageAsync(http.HttpContext.User, default));
        db.AuthorizationCompanyId = s.OtherCompany;
        ((ClaimsIdentity)http.HttpContext.User.Identity!).RemoveClaim(http.HttpContext.User.FindFirst(CompanyClaims.CompanyId)!);
        ((ClaimsIdentity)http.HttpContext.User.Identity!).AddClaim(new(CompanyClaims.CompanyId, s.OtherCompany.ToString()));
        Assert.False(await service.CanManageAsync(http.HttpContext.User, default));
    }

    [Fact]
    public async Task Platform_membership_writes_require_global_authority_reject_escalation_and_audit_the_individual()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var service = new PlatformMembershipService(db, Navigation(db, http), http, new HrmsAuditWriter(db, http), new NavigationCacheSignal());
        var target = new UserAccount { Email = Guid.NewGuid() + "@example.invalid", PasswordHash = "unused", IsActive = true };
        db.Add(target); await db.SaveChangesAsync();
        Assert.False((await service.SaveAsync(target.Id, s.Role, Today, null, false, default)).Succeeded);
        var management = await db.Modules.SingleAsync(m => m.ModuleCode == "USER_ACCESS_GROUP_SETUP");
        db.AddRange(new RoleModulePermission { RoleId = s.Role, ModuleId = management.Id, CanView = true, CanEdit = true },
            new PlatformUserRole { UserId = s.User, RoleId = s.Role, ValidFrom = Today });
        await db.SaveChangesAsync();
        http.HttpContext!.Items.Clear();
        var developer = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
        Assert.False((await service.SaveAsync(target.Id, developer.Id, Today, null, false, default)).Succeeded);
        Assert.False(await db.PlatformUserRoles.AnyAsync(r => r.UserId == target.Id));
        Assert.True((await service.SaveAsync(target.Id, s.Role, Today, null, false, default)).Succeeded);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.UserId == s.User && a.EntityType == "UserAccessGroup"
            && a.EntityId == target.Id && a.ActionDescription == "Saved explicit platform membership."));
        Assert.False(await db.UserCompanyAccesses.AnyAsync(g => g.UserId == target.Id));
        Assert.True((await service.SaveAsync(target.Id, s.Role, Today, null, true, default)).Succeeded);
        Assert.False(await db.PlatformUserRoles.AnyAsync(r => r.UserId == target.Id));
    }

    [Fact]
    public async Task The_last_usable_platform_administrator_cannot_remove_or_expire_their_membership()
    {
        var isolated = new SqlServerFixture(); await isolated.InitializeAsync();
        try
        {
            var local = new CompanyScopedAuthorizationTests(isolated); var s = await local.SeedAsync();
            var http = Http(s.User, s.Company); await using var db = isolated.NewScopedContext(s.Company, http);
            var developer = await db.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
            db.PlatformUserRoles.RemoveRange(await db.PlatformUserRoles.ToListAsync());
            db.Add(new PlatformUserRole { UserId = s.User, RoleId = developer.Id, ValidFrom = Today.AddDays(-1) });
            await db.SaveChangesAsync();
            var service = new PlatformMembershipService(db, Navigation(db, http), http, new HrmsAuditWriter(db, http), new NavigationCacheSignal());
            Assert.False((await service.SaveAsync(s.User, developer.Id, Today, null, true, default)).Succeeded);
            Assert.False((await service.SaveAsync(s.User, developer.Id, Today.AddDays(-2), Today.AddDays(-1), false, default)).Succeeded);
            Assert.Single(await db.PlatformUserRoles.ToListAsync());
        }
        finally { await isolated.DisposeAsync(); }
    }

    [Fact]
    public async Task Company_access_management_lists_home_employees_only_and_rejects_unauthorized_targets_and_foreign_home_users()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var accessModule = await db.Modules.SingleAsync(m => m.ModuleCode == "COMPANY_COMPANY_ACCESS_SETUP");
        db.Add(new RoleModulePermission { RoleId = s.Role, CompanyId = s.Company, ModuleId = accessModule.Id, CanView = true, CanCreate = true, CanEdit = true, CanDelete = true });
        var forbidden = Company("OUT"); db.Add(forbidden); await db.SaveChangesAsync();
        async Task<UserAccount> Account(long home)
        {
            var employee = new Employee { CompanyId = home, FullName = "Synthetic account", EmployeeNo = Guid.NewGuid().ToString("N"), IsActive = true };
            db.Add(employee); await db.SaveChangesAsync();
            var user = new UserAccount { EmployeeId = employee.Id, Email = Guid.NewGuid() + "@example.invalid", PasswordHash = "unused", IsActive = true };
            db.Add(user); await db.SaveChangesAsync(); return user;
        }
        var guest = await Account(s.OtherCompany); var local = await Account(s.Company);
        db.AddRange(new UserCompanyAccess { UserId = guest.Id, CompanyId = s.Company }, new UserCompanyAccess { UserId = local.Id, CompanyId = forbidden.Id });
        await db.SaveChangesAsync();
        var scope = new CurrentCompanyContext(http); var time = new CompanyTimeService(db, scope); var nav = Navigation(db, http);
        HrmsLogin.Pages.Dashboard.CompanyAccessSetupModel Page() => new(db, nav, new RoleDashboardResolver(new RoleDashboardCatalog()), new CompanyContextService(db, time), new HrmsAuditWriter(db, http), time)
        { PageContext = new PageContext { HttpContext = http.HttpContext! } };
        var page = Page(); Assert.IsType<PageResult>(await page.OnGetAsync("system-developer", default));
        Assert.Contains(page.Users, u => u.Id == local.Id); Assert.DoesNotContain(page.Users, u => u.Id == guest.Id);
        await Page().OnPostGrantAsync("system-developer", s.User, forbidden.Id, false, Today, null, default);
        Assert.False(await db.UserCompanyAccesses.AnyAsync(g => g.UserId == s.User && g.CompanyId == forbidden.Id));
        var existing = await db.UserCompanyAccesses.SingleAsync(g => g.UserId == local.Id && g.CompanyId == forbidden.Id);
        await Page().OnPostRevokeAsync("system-developer", existing.Id, local.Id, default);
        Assert.True(await db.UserCompanyAccesses.AnyAsync(g => g.Id == existing.Id));
        Assert.IsType<ForbidResult>(await Page().OnPostRevokeAsync("system-developer", existing.Id, guest.Id, default));
        await Page().OnPostGrantAsync("system-developer", local.Id, s.OtherCompany, false, Today, null, default);
        Assert.True(await db.UserCompanyAccesses.AnyAsync(g => g.UserId == local.Id && g.CompanyId == s.OtherCompany));
    }

    [Fact]
    public async Task Company_and_platform_permission_matrices_follow_module_setup_tree_order_without_cross_scope_writes()
    {
        var s = await SeedAsync(); var http = Http(s.User, s.Company); await using var db = fixture.NewScopedContext(s.Company, http);
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        // Build a cross-scope hierarchy matching live System Setup -> Current Company Admin / System Config:
        // Root (COMPANY GROUP) -> Section A (SYSTEM GROUP, ord=3) -> Page A1 (ord=10), Page A2 (ord=30)
        //                      -> Section B (SYSTEM GROUP, ord=4) -> Page B1 (ord=20)
        var rootGroup = new Module { ModuleCode = "ROOT_" + suffix, ModuleName = "Root Setup", ModuleType = "GROUP", WorkspaceScope = "COMPANY", SortOrder = 9, IsActive = true };
        db.Add(rootGroup); await db.SaveChangesAsync();

        var sectionA = new Module { ModuleCode = "SECA_" + suffix, ModuleName = "Section A", ParentModuleId = rootGroup.Id, ModuleType = "GROUP", WorkspaceScope = "SYSTEM", SortOrder = 3, IsActive = true };
        var sectionB = new Module { ModuleCode = "SECB_" + suffix, ModuleName = "Section B", ParentModuleId = rootGroup.Id, ModuleType = "GROUP", WorkspaceScope = "SYSTEM", SortOrder = 4, IsActive = true };
        var hrGroup = new Module { ModuleCode = "HRG_" + suffix, ModuleName = "HR Group", ParentModuleId = rootGroup.Id, ModuleType = "GROUP", WorkspaceScope = "COMPANY", SortOrder = 5, IsActive = true };
        db.AddRange(sectionA, sectionB, hrGroup); await db.SaveChangesAsync();

        var pageA1 = new Module { ModuleCode = "PA1_" + suffix, ModuleName = "Page A1", ParentModuleId = sectionA.Id, ModuleType = "PAGE", RouteSlug = "pa1-" + suffix.ToLowerInvariant(), WorkspaceScope = "COMPANY", SortOrder = 10, IsActive = true, SupportsEdit = true };
        var pageA2 = new Module { ModuleCode = "PA2_" + suffix, ModuleName = "Page A2", ParentModuleId = sectionA.Id, ModuleType = "PAGE", RouteSlug = "pa2-" + suffix.ToLowerInvariant(), WorkspaceScope = "COMPANY", SortOrder = 30, IsActive = true };
        var pageB1 = new Module { ModuleCode = "PB1_" + suffix, ModuleName = "Page B1", ParentModuleId = sectionB.Id, ModuleType = "PAGE", RouteSlug = "pb1-" + suffix.ToLowerInvariant(), WorkspaceScope = "COMPANY", SortOrder = 20, IsActive = true };
        var platformInHr = new Module { ModuleCode = "SYS_" + suffix, ModuleName = "Platform In HR", ParentModuleId = hrGroup.Id, ModuleType = "PAGE", RouteSlug = "sys-" + suffix.ToLowerInvariant(), WorkspaceScope = "SYSTEM", SortOrder = 1, IsActive = true };
        db.AddRange(pageA1, pageA2, pageB1, platformInHr); await db.SaveChangesAsync();

        var service = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), new NavigationCacheSignal(), new CurrentCompanyContext(http));

        // 1. Company Permissions keeps Section A & Section B as read-only structural containers under Root Setup,
        //    so Page B1 (ord=20) stays inside Section B instead of jumping before Page A2 (ord=30) at root!
        var companyMatrix = (await service.GetMatrixAsync(s.Role))!;
        var branchCodes = companyMatrix.Rows
            .Where(r => r.ModuleCode.EndsWith("_" + suffix, StringComparison.Ordinal))
            .Select(r => (r.ModuleCode, r.Depth, r.IsStructuralContainer))
            .ToArray();
        Assert.Equal(
            [
                ("ROOT_" + suffix, 0, false),
                ("SECA_" + suffix, 1, true),
                ("PA1_" + suffix, 2, false),
                ("PA2_" + suffix, 2, false),
                ("SECB_" + suffix, 1, true),
                ("PB1_" + suffix, 2, false),
                ("HRG_" + suffix, 1, false)
            ],
            branchCodes);

        // 2. Saving Company Permissions grants child pages cleanly and NEVER writes a permission row for SYSTEM containers
        var saveOk = await service.SaveAsync(s.Role,
        [
            new AccessRightPostedRow { ModuleId = rootGroup.Id, CanView = true },
            new AccessRightPostedRow { ModuleId = sectionA.Id, CanView = true }, // forged cross-scope container must be ignored
            new AccessRightPostedRow { ModuleId = pageA1.Id, CanView = true, CanEdit = true },
            new AccessRightPostedRow { ModuleId = pageB1.Id, CanView = true }
        ], s.User, true);
        Assert.True(saveOk.Succeeded, saveOk.Message);
        Assert.True(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.CompanyId == s.Company && p.ModuleId == pageA1.Id && p.CanEdit));
        Assert.True(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.CompanyId == s.Company && p.ModuleId == pageB1.Id && p.CanView));
        Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.ModuleId == sectionA.Id));
        var grantLog = await db.AuditLogs.Where(a => a.CompanyId == s.Company && a.EntityType == "AccessRight" && a.EntityId == s.Role)
            .OrderByDescending(a => a.Id).FirstAsync();
        var grantEntry = AuditTrailDisplay.Render(grantLog, TimeZoneInfo.Utc, null, true);
        Assert.Contains(grantEntry.Changes, change => change.Field == $"Page A1 ({pageA1.ModuleCode}) · Edit"
            && change.Before == "Not granted" && change.After == "Granted");
        Assert.DoesNotContain(grantEntry.Changes, change => change.Field.EndsWith("· Delete"));

        // 3. Clearing editable Root Setup cascades THROUGH structural containers Section A & B to clear child pages
        var cascadeOk = await service.SaveAsync(s.Role,
        [
            new AccessRightPostedRow { ModuleId = pageA1.Id, CanView = true, CanEdit = true },
            new AccessRightPostedRow { ModuleId = pageB1.Id, CanView = true }
        ], s.User, true);
        Assert.True(cascadeOk.Succeeded, cascadeOk.Message);
        Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.CompanyId == s.Company && p.ModuleId == pageA1.Id));
        Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.RoleId == s.Role && p.CompanyId == s.Company && p.ModuleId == pageB1.Id));

        // 4. Platform Permissions keeps Root Setup & HR Group as structural containers so Platform In HR stays nested
        db.PlatformPermissionEditor = true;
        var platformMatrix = (await service.GetMatrixAsync(s.Role))!;
        var platformBranch = platformMatrix.Rows
            .Where(r => r.ModuleCode.EndsWith("_" + suffix, StringComparison.Ordinal))
            .Select(r => (r.ModuleCode, r.Depth, r.IsStructuralContainer))
            .ToArray();
        Assert.Equal(
            [
                ("ROOT_" + suffix, 0, true),
                ("SECA_" + suffix, 1, false),
                ("SECB_" + suffix, 1, false),
                ("HRG_" + suffix, 1, true),
                ("SYS_" + suffix, 2, false)
            ],
            platformBranch);
    }
}
