using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class SystemThemePermissionTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, CompanyTimeService.Resolve(null)).DateTime);

    private sealed class TestThemeStub(ISystemThemeService inner) : ISystemThemeService
    {
        public Task<string> GetThemeAsync(CancellationToken cancellationToken = default) => inner.GetThemeAsync(cancellationToken);
        public Task<SystemThemeState> GetThemeStateAsync(CancellationToken cancellationToken = default) => inner.GetThemeStateAsync(cancellationToken);
        public Task SetThemeAsync(string theme, string? customColor, long? userId, CancellationToken cancellationToken = default) =>
            inner.SetThemeAsync(theme, customColor, userId, cancellationToken);
    }

    private sealed class TestCompanySchema : ICompanySchemaService
    {
        public Task EnsureReadyAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static IHttpContextAccessor Http(long userId, long companyId, string roleCode = "SUPER_ADMIN") =>
        new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                    new Claim(ClaimTypes.Role, roleCode),
                    new Claim(CompanyClaims.CompanyId, companyId.ToString()),
                    new Claim(CompanyClaims.CompanyCode, "THM"),
                    new Claim(CompanyClaims.CompanyName, "Theme Test Co")
                ], "fixture"))
            }
        };

    private static NavigationPermissionService BuildNavigation(
        HrmsDbContext db,
        IHttpContextAccessor http,
        INavigationCacheSignal? signal = null) =>
        new(
            db,
            new RoleDashboardCatalog(),
            new MemoryCache(new MemoryCacheOptions()),
            signal ?? new NavigationCacheSignal(),
            Options.Create(new NavigationOptions
            {
                DatabaseDriven = true,
                CacheSeconds = 0,
                SystemAccountRoleCodes = []
            }),
            NullLogger<NavigationPermissionService>.Instance,
            http,
            new CompanyTimeService(db, new CurrentCompanyContext(http)));

    private sealed record SeededEnvironment(
        long CompanyId,
        long DeveloperUserId,
        long SuperAdminUserId,
        long CustomUserId,
        long DeveloperRoleId,
        long SuperAdminRoleId,
        long HrRoleId,
        long CustomRoleId,
        long ItSetupId,
        long AccessRightModuleId,
        long GlobalParamModuleId);

    private async Task<SeededEnvironment> EnsureScopedEnvironmentAsync(SqlServerFixture? targetFixture = null)
    {
        var activeFixture = targetFixture ?? fixture;
        await using var db = activeFixture.NewContext();
        if (await db.Database.SqlQueryRaw<int>(
                "SELECT CASE WHEN OBJECT_ID('dbo.company_authorization_migrations','U') IS NULL THEN 0 ELSE 1 END AS Value")
                .SingleAsync() == 0)
        {
            var parent = new Module
            {
                ModuleCode = "IT_SETUP",
                ModuleName = "IT Setup",
                ModuleType = "GROUP",
                WorkspaceScope = "SYSTEM",
                IsActive = true
            };
            db.Add(parent);
            await db.SaveChangesAsync();

            var baseModules = new[]
            {
                ("ACCESS_RIGHT_SETUP", "access-right-setup"),
                ("USER_ACCESS_GROUP_SETUP", "user-access-group-setup"),
                ("COMPANY_ACCESS_SETUP", "company-access-setup"),
                ("SYSTEM_PARAMETER_SETUP", "system-parameter-setup"),
                ("MODULE_SETUP", "module-setup"),
                ("USER_GROUP_SETUP", "user-group-setup"),
                ("COMPANY", "company"),
                ("EMAIL_TEMPLATES", "email-templates"),
                ("EMPLOYEE_LIST", "employee-list")
            };
            foreach (var (code, slug) in baseModules)
            {
                db.Add(new Module
                {
                    ModuleCode = code,
                    ModuleName = code,
                    RouteSlug = slug,
                    ModuleType = "PAGE",
                    WorkspaceScope = code == "EMPLOYEE_LIST" ? "COMPANY" : "SYSTEM",
                    DataScope = "COMPANY",
                    ParentModuleId = parent.Id,
                    IsActive = true,
                    SupportsCreate = true,
                    SupportsEdit = true,
                    SupportsDelete = true
                });
            }

            var devRole = new Role { RoleCode = "SYSTEM_DEVELOPER", RoleName = "System Developer", IsActive = true };
            var saRole = new Role { RoleCode = "SUPER_ADMIN", RoleName = "Super Admin", IsActive = true };
            var hrRole = new Role { RoleCode = "HR_MANAGER", RoleName = "HR Manager", IsActive = true };
            var company = new Company
            {
                CompanyCode = "THM01",
                CompanyName = "Theme Test Co",
                IsActive = true,
                Timezone = "Asia/Kuala_Lumpur"
            };
            db.AddRange(devRole, saRole, hrRole, company);
            await db.SaveChangesAsync();

            var devEmp = new Employee { CompanyId = company.Id, FullName = "Dev Tester", EmployeeNo = "THMDEV1", IsActive = true };
            var saEmp = new Employee { CompanyId = company.Id, FullName = "SA Tester", EmployeeNo = "THMSA1", IsActive = true };
            db.AddRange(devEmp, saEmp);
            await db.SaveChangesAsync();

            var devUserId = await activeFixture.AddUserAsync("thm-dev@example.invalid");
            var saUserId = await activeFixture.AddUserAsync("thm-sa@example.invalid");
            var devUser = await db.Users.SingleAsync(u => u.Id == devUserId);
            var saUser = await db.Users.SingleAsync(u => u.Id == saUserId);
            devUser.EmployeeId = devEmp.Id;
            saUser.EmployeeId = saEmp.Id;

            db.AddRange(
                new UserCompanyAccess { UserId = devUserId, CompanyId = company.Id, ValidFrom = Today.AddDays(-2) },
                new UserCompanyAccess { UserId = saUserId, CompanyId = company.Id, ValidFrom = Today.AddDays(-2) },
                new UserRole { UserId = devUserId, RoleId = devRole.Id, IsPrimary = true, ValidFrom = Today.AddDays(-3) },
                new UserRole { UserId = saUserId, RoleId = saRole.Id, IsPrimary = true, ValidFrom = Today.AddDays(-3) });

            foreach (var module in await db.Modules.Where(m => m.ModuleType == "PAGE").ToListAsync())
            {
                db.Add(new RoleModulePermission { RoleId = devRole.Id, ModuleId = module.Id, CanView = true, CanEdit = true, CanCreate = true });
                db.Add(new RoleModulePermission { RoleId = saRole.Id, ModuleId = module.Id, CanView = true, CanEdit = true, CanCreate = true });
            }

            await db.SaveChangesAsync();
            await db.Database.OpenConnectionAsync();
            await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveCompanyScopedAuthorization',@value=1;");
            await db.Database.ExecuteSqlRawAsync(
                await File.ReadAllTextAsync(Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Database/135_CompanyScopedAuthorization.sql")));
        }

        await using var verify = activeFixture.NewScopedContext();
        var co = await verify.Companies.OrderBy(c => c.Id).FirstAsync();
        var devR = await verify.Roles.SingleAsync(r => r.RoleCode == "SYSTEM_DEVELOPER");
        var saR = await verify.Roles.SingleAsync(r => r.RoleCode == "SUPER_ADMIN");
        var hrR = await verify.Roles.SingleAsync(r => r.RoleCode == "HR_MANAGER");
        var itSetup = await verify.Modules.SingleAsync(m => m.ModuleCode == "IT_SETUP");
        var accessRight = await verify.Modules.SingleAsync(m => m.ModuleCode == "ACCESS_RIGHT_SETUP");
        var globalParam = await verify.Modules.SingleAsync(m => m.ModuleCode == "SYSTEM_PARAMETER_GLOBAL");
        var devU = await verify.Users.SingleAsync(u => u.Email == "thm-dev@example.invalid");
        var saU = await verify.Users.SingleAsync(u => u.Email == "thm-sa@example.invalid");

        var customRole = await verify.Roles.FirstOrDefaultAsync(r => r.RoleCode == "BRAND_ADMIN");
        if (customRole is null)
        {
            customRole = new Role { RoleCode = "BRAND_ADMIN", RoleName = "Brand Admin", IsActive = true };
            verify.Add(customRole);
            await verify.SaveChangesAsync();
        }

        var customUser = await verify.Users.FirstOrDefaultAsync(u => u.Email == "thm-brand@example.invalid");
        if (customUser is null)
        {
            var customEmp = new Employee { CompanyId = co.Id, FullName = "Brand Admin", EmployeeNo = "THMBR1", IsActive = true };
            verify.Add(customEmp);
            await verify.SaveChangesAsync();
            var customId = await activeFixture.AddUserAsync("thm-brand@example.invalid");
            customUser = await verify.Users.SingleAsync(u => u.Id == customId);
            customUser.EmployeeId = customEmp.Id;
            verify.Add(new UserCompanyAccess { UserId = customId, CompanyId = co.Id, ValidFrom = Today.AddDays(-2) });
            verify.Add(new PlatformUserRole { UserId = customId, RoleId = customRole.Id, IsPrimary = true, ValidFrom = Today.AddDays(-2) });
            await verify.SaveChangesAsync();
        }

        // Ensure IT_SETUP parent has platform CanView for SYSTEM_DEVELOPER & SUPER_ADMIN so Platform Permissions hierarchy enables SYSTEM_PARAMETER_GLOBAL.
        foreach (var roleId in new[] { devR.Id, saR.Id })
        {
            if (!await verify.RoleModulePermissions.AnyAsync(p => p.RoleId == roleId && p.ModuleId == itSetup.Id && p.CompanyId == null))
            {
                verify.RoleModulePermissions.Add(new RoleModulePermission
                {
                    RoleId = roleId,
                    ModuleId = itSetup.Id,
                    CompanyId = null,
                    CanView = true
                });
            }
        }
        await verify.SaveChangesAsync();

        return new SeededEnvironment(
            co.Id,
            devU.Id,
            saU.Id,
            customUser.Id,
            devR.Id,
            saR.Id,
            hrR.Id,
            customRole.Id,
            itSetup.Id,
            accessRight.Id,
            globalParam.Id);
    }

    private static async Task<AccessRightSaveResult> SetThemeActionGrantAsync(
        HrmsDbContext db,
        IHttpContextAccessor http,
        INavigationCacheSignal signal,
        long actingUserId,
        long targetRoleId,
        bool grantGlobalParamView,
        bool grantThemeAction)
    {
        db.PlatformPermissionEditor = true;
        var service = new AccessRightSetupService(db, new HrmsAuditWriter(db, http), signal, new CurrentCompanyContext(http));
        var matrix = await service.GetMatrixAsync(targetRoleId);
        Assert.NotNull(matrix);

        var globalParamRow = matrix!.Rows.Single(r => r.ModuleCode == "SYSTEM_PARAMETER_GLOBAL");
        var themeAction = globalParamRow.Actions.Single(a => a.ActionCode == SystemThemeAccess.ActionCode);

        var posted = matrix.Rows
            .Where(r => !r.IsStructuralContainer)
            .Select(r =>
            {
                var actionIds = r.Actions.Where(a => a.IsAllowed).Select(a => a.ActionId).ToHashSet();
                var canView = r.Flags.CanView;
                if (r.ModuleCode == "IT_SETUP" && grantGlobalParamView)
                {
                    canView = true;
                }
                if (r.ModuleId == globalParamRow.ModuleId)
                {
                    canView = grantGlobalParamView;
                    if (grantThemeAction) actionIds.Add(themeAction.ActionId);
                    else actionIds.Remove(themeAction.ActionId);
                }

                return new AccessRightPostedRow
                {
                    ModuleId = r.ModuleId,
                    CanView = canView,
                    CanCreate = r.Flags.CanCreate,
                    CanEdit = r.Flags.CanEdit,
                    CanDelete = r.Flags.CanDelete,
                    CanApprove = r.Flags.CanApprove,
                    CanExport = r.Flags.CanExport,
                    CanViewSensitive = r.Flags.CanViewSensitive,
                    AllowedActionIds = actionIds.ToList()
                };
            })
            .ToList();

        return await service.SaveAsync(targetRoleId, posted, actingUserId, canEdit: true);
    }

    [Fact]
    public async Task EnsureActionSeededAsync_seeds_theme_manage_once_and_preserves_revocation()
    {
        var env = await EnsureScopedEnvironmentAsync();
        var signal = new NavigationCacheSignal();
        var devHttp = Http(env.DeveloperUserId, env.CompanyId, "SYSTEM_DEVELOPER");

        await using var db = fixture.NewScopedContext(env.CompanyId, devHttp);
        await SystemThemeAccess.EnsureActionSeededAsync(db, signal);
        await SystemThemeAccess.EnsureActionSeededAsync(db, signal);

        var actions = await db.ModuleActions.AsNoTracking()
            .Where(a => a.ModuleId == env.GlobalParamModuleId && a.ActionCode == SystemThemeAccess.ActionCode)
            .ToListAsync();
        var action = Assert.Single(actions);
        Assert.True(action.IsActive);

        Assert.True(await db.RoleModuleActionPermissions.AsNoTracking()
            .AnyAsync(p => p.CompanyId == null && p.RoleId == env.DeveloperRoleId && p.ModuleActionId == action.Id && p.IsAllowed));
        Assert.True(await db.RoleModuleActionPermissions.AsNoTracking()
            .AnyAsync(p => p.CompanyId == null && p.RoleId == env.SuperAdminRoleId && p.ModuleActionId == action.Id && p.IsAllowed));
        Assert.False(await db.RoleModuleActionPermissions.AsNoTracking()
            .AnyAsync(p => p.RoleId == env.HrRoleId && p.ModuleActionId == action.Id));
        Assert.False(await db.RoleModuleActionPermissions.AsNoTracking()
            .AnyAsync(p => p.RoleId == env.CustomRoleId && p.ModuleActionId == action.Id));

        // Revoke theme.manage from SUPER_ADMIN and verify re-running EnsureActionSeededAsync never re-grants it.
        var revokeResult = await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.SuperAdminRoleId, true, false);
        Assert.True(revokeResult.Succeeded, revokeResult.Message);

        await SystemThemeAccess.EnsureActionSeededAsync(db, signal);
        Assert.False(await db.RoleModuleActionPermissions.AsNoTracking()
            .AnyAsync(p => p.CompanyId == null && p.RoleId == env.SuperAdminRoleId && p.ModuleActionId == action.Id && p.IsAllowed));

        // Restore grant so sibling tests start cleanly.
        var restoreResult = await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.SuperAdminRoleId, true, true);
        Assert.True(restoreResult.Succeeded, restoreResult.Message);
    }

    [Fact]
    public async Task Configurable_permission_governs_CanManageAsync_ThemeModel_audit_and_custom_roles()
    {
        var env = await EnsureScopedEnvironmentAsync();
        var signal = new NavigationCacheSignal();
        var devHttp = Http(env.DeveloperUserId, env.CompanyId, "SYSTEM_DEVELOPER");

        await using var db = fixture.NewScopedContext(env.CompanyId, devHttp);
        await SystemThemeAccess.EnsureActionSeededAsync(db, signal);

        // Make sure SUPER_ADMIN has theme.manage, BRAND_ADMIN does not yet.
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.SuperAdminRoleId, true, true)).Succeeded);
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.CustomRoleId, false, false)).Succeeded);

        // 1. SUPER_ADMIN with theme.manage can view & update the global theme and write an audit log.
        var saHttp = Http(env.SuperAdminUserId, env.CompanyId, "SUPER_ADMIN");
        await using (var saDb = fixture.NewScopedContext(env.CompanyId, saHttp))
        {
            var nav = BuildNavigation(saDb, saHttp, signal);
            Assert.True(await SystemThemeAccess.CanManageAsync(saHttp.HttpContext!.User, nav, saDb));

            saHttp.HttpContext!.Request.Headers["Accept"] = "application/json";
            var page = new ThemeModel(new SystemThemeService(saDb), nav, saDb, new HrmsAuditWriter(saDb, saHttp))
            {
                PageContext = new PageContext { HttpContext = saHttp.HttpContext! }
            };
            var result = await page.OnPostAsync("green", null, null, default);
            var json = Assert.IsType<JsonResult>(result);
            Assert.NotNull(json.Value);
            Assert.Equal("green", await new SystemThemeService(saDb).GetThemeAsync());

            var auditExists = await saDb.AuditLogs.AsNoTracking()
                .AnyAsync(a => a.UserId == env.SuperAdminUserId
                    && a.EntityType == "SystemSetting"
                    && a.MetadataJson != null
                    && a.MetadataJson.Contains("UI_THEME")
                    && a.MetadataJson.Contains("green"));
            Assert.True(auditExists);
        }

        // 2. Revoking theme.manage from SUPER_ADMIN blocks CanManageAsync and ThemeModel (even when CanView/CanEdit remain).
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.SuperAdminRoleId, true, false)).Succeeded);

        var revokedSaHttp = Http(env.SuperAdminUserId, env.CompanyId, "SUPER_ADMIN");
        await using (var revokedDb = fixture.NewScopedContext(env.CompanyId, revokedSaHttp))
        {
            var nav = BuildNavigation(revokedDb, revokedSaHttp, signal);
            Assert.False(await SystemThemeAccess.CanManageAsync(revokedSaHttp.HttpContext!.User, nav, revokedDb));

            revokedSaHttp.HttpContext!.Request.Headers["Accept"] = "application/json";
            var page = new ThemeModel(new SystemThemeService(revokedDb), nav, revokedDb, new HrmsAuditWriter(revokedDb, revokedSaHttp))
            {
                PageContext = new PageContext { HttpContext = revokedSaHttp.HttpContext! }
            };
            var deniedJson = Assert.IsType<ObjectResult>(await page.OnPostAsync("brown", null, null, default));
            Assert.Equal(StatusCodes.Status403Forbidden, deniedJson.StatusCode);

            revokedSaHttp.HttpContext.Request.Headers.Remove("Accept");
            Assert.IsType<ForbidResult>(await page.OnPostAsync("brown", null, null, default));
            Assert.Equal("green", await new SystemThemeService(revokedDb).GetThemeAsync());
        }

        // 3. Even SYSTEM_DEVELOPER cannot change theme when theme.manage is revoked from SYSTEM_DEVELOPER.
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.DeveloperRoleId, true, false)).Succeeded);
        var revokedDevHttp = Http(env.DeveloperUserId, env.CompanyId, "SYSTEM_DEVELOPER");
        await using (var devCheckDb = fixture.NewScopedContext(env.CompanyId, revokedDevHttp))
        {
            var nav = BuildNavigation(devCheckDb, revokedDevHttp, signal);
            Assert.False(await SystemThemeAccess.CanManageAsync(revokedDevHttp.HttpContext!.User, nav, devCheckDb));
        }

        // 4. Granting theme.manage to custom role BRAND_ADMIN lets custom role set custom palette color!
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.CustomRoleId, true, true)).Succeeded);
        var customHttp = Http(env.CustomUserId, env.CompanyId, "BRAND_ADMIN");
        await using (var customDb = fixture.NewScopedContext(env.CompanyId, customHttp))
        {
            var nav = BuildNavigation(customDb, customHttp, signal);
            Assert.True(await SystemThemeAccess.CanManageAsync(customHttp.HttpContext!.User, nav, customDb));

            customHttp.HttpContext!.Request.Headers["Accept"] = "application/json";
            var page = new ThemeModel(new SystemThemeService(customDb), nav, customDb, new HrmsAuditWriter(customDb, customHttp))
            {
                PageContext = new PageContext { HttpContext = customHttp.HttpContext! }
            };
            Assert.IsType<JsonResult>(await page.OnPostAsync("custom", "#198754", null, default));

            var state = await new SystemThemeService(customDb).GetThemeStateAsync();
            Assert.Equal("custom", state.Theme);
            Assert.Equal("#198754", state.CustomColor);
        }

        // Restore SYSTEM_DEVELOPER and SUPER_ADMIN grants and reset theme to blue.
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.DeveloperRoleId, true, true)).Succeeded);
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.SuperAdminRoleId, true, true)).Succeeded);
        Assert.True((await SetThemeActionGrantAsync(db, devHttp, signal, env.DeveloperUserId, env.CustomRoleId, false, false)).Succeeded);
    }

    [Fact]
    public async Task Real_Razor_pages_gate_theme_switcher_and_Theme_endpoint_by_permission()
    {
        var env = await EnsureScopedEnvironmentAsync();
        await using (var setupDb = fixture.NewScopedContext(env.CompanyId))
        {
            await SystemThemeAccess.EnsureActionSeededAsync(setupDb);
            var devHttp = Http(env.DeveloperUserId, env.CompanyId, "SYSTEM_DEVELOPER");
            await SetThemeActionGrantAsync(setupDb, devHttp, new NavigationCacheSignal(), env.DeveloperUserId, env.SuperAdminRoleId, true, true);
            await new SystemThemeService(setupDb).SetThemeAsync("blue", null, env.DeveloperUserId);
        }

        var root = ModuleAuditNavigationMigrationTests.Root();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ThemeModel).Assembly.GetName().Name,
            ContentRootPath = root,
            EnvironmentName = "Development"
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var catalog = new TranslationCatalog(Path.Combine(root, "Resources", "i18n"));
        Loc.Initialize(catalog);
        builder.Services.AddSingleton(catalog);
        builder.Services.AddSingleton<IStringLocalizerFactory, JsonStringLocalizerFactory>();
        builder.Services.AddTransient(typeof(IStringLocalizer<>), typeof(StringLocalizer<>));
        builder.Services.AddTransient<IStringLocalizer>(sp =>
            sp.GetRequiredService<IStringLocalizerFactory>().Create(typeof(HrmsLogin.SharedResource)));
        builder.Services.AddScoped<UserLanguagePreferenceService>();

        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o => { o.LoginPath = "/Login"; o.AccessDeniedPath = "/AccessDenied"; });
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddRazorPages().AddApplicationPart(typeof(ThemeModel).Assembly);
        builder.Services.Configure<CompanyAuthorizationOptions>(o => o.Enabled = true);
        builder.Services.Configure<NavigationOptions>(o =>
        {
            o.DatabaseDriven = true;
            o.CacheSeconds = 0;
            o.SystemAccountRoleCodes = [];
        });
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<INavigationCacheSignal, NavigationCacheSignal>();
        builder.Services.AddScoped(_ => fixture.NewScopedContext());
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddSingleton<IRoleDashboardCatalog, RoleDashboardCatalog>();
        builder.Services.AddSingleton<IRoleDashboardResolver, RoleDashboardResolver>();
        builder.Services.AddScoped<INavigationPermissionService, NavigationPermissionService>();
        builder.Services.AddScoped<ISystemThemeService>(sp =>
            new TestThemeStub(new SystemThemeService(sp.GetRequiredService<HrmsDbContext>())));
        builder.Services.AddScoped<ICurrentCompanyContext, CurrentCompanyContext>();
        builder.Services.AddScoped<ICompanyTimeService, CompanyTimeService>();
        builder.Services.AddScoped<ICompanyContextService, CompanyContextService>();
        builder.Services.AddScoped<ISystemParameterService, SystemParameterService>();
        builder.Services.AddScoped<IHrmsAuditWriter, HrmsAuditWriter>();
        builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
        builder.Services.AddScoped<IAdminLockoutGuard, AdminLockoutGuard>();
        builder.Services.AddScoped<IAccessRightSetupService, AccessRightSetupService>();
        builder.Services.AddScoped<ICompanySchemaService, TestCompanySchema>();
        builder.Services.AddScoped<HrSetupWriteService>();
        builder.Services.AddScoped<CompanyBrowseAccess>();
        builder.Services.AddScoped<CompanyBrowseService>();

        await using var host = builder.Build();
        host.UseDeveloperExceptionPage();
        host.UseStaticFiles();
        host.UseRouting();
        host.UseAuthentication();
        host.UseMiddleware<CompanyContextGuardMiddleware>();
        host.UseMiddleware<DatabaseNavigationAccessMiddleware>();
        host.UseAuthorization();
        host.MapRazorPages();

        host.MapGet("/_theme-fixture/login", async (HttpContext context) =>
        {
            var identity = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, env.SuperAdminUserId.ToString()),
                    new Claim(ClaimTypes.Role, "SUPER_ADMIN"),
                    new Claim(ClaimTypes.Email, "thm-sa@example.invalid"),
                    new Claim(CompanyClaims.CompanyId, env.CompanyId.ToString()),
                    new Claim(CompanyClaims.CompanyCode, "THM01"),
                    new Claim(CompanyClaims.CompanyName, "Theme Test Co")
                ],
                CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
            return Results.Ok();
        });

        await host.StartAsync();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true })
            {
                BaseAddress = new Uri(host.Urls.Single())
            };
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/_theme-fixture/login")).StatusCode);

            // 1. Platform Access Rights renders theme.manage action AND layout renders top-bar Theme switcher for SUPER_ADMIN.
            var rightsHtml = WebUtility.HtmlDecode(
                await client.GetStringAsync($"/Dashboard/super-admin/module/platform-access-rights?groupId={env.SuperAdminRoleId}"));
            Assert.Contains("data-theme-menu", rightsHtml);
            Assert.Contains("Global theme", rightsHtml);
            Assert.DoesNotContain("Developer only", rightsHtml);
            Assert.Contains(SystemThemeAccess.ActionCode, rightsHtml);
            Assert.Contains(SystemThemeAccess.ActionLabel, rightsHtml);

            var csrf = WebUtility.HtmlDecode(
                Regex.Match(rightsHtml, "data-token=\"([^\"]+)\"").Groups[1].Value);
            Assert.NotEmpty(csrf);

            // 2. Authorized SUPER_ADMIN changes the global theme via POST /Theme.
            var themeReq = new HttpRequestMessage(HttpMethod.Post, "/Theme")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrf,
                    ["theme"] = "green",
                    ["customColor"] = "#198754"
                })
            };
            themeReq.Headers.Add("Accept", "application/json");
            var themeResp = await client.SendAsync(themeReq);
            Assert.Equal(HttpStatusCode.OK, themeResp.StatusCode);
            Assert.Contains("\"green\"", await themeResp.Content.ReadAsStringAsync());

            // 3. Revoke theme.manage from SUPER_ADMIN and verify top-bar switcher disappears and POST /Theme returns 403.
            await using (var revokeDb = fixture.NewScopedContext(env.CompanyId))
            {
                var devHttp = Http(env.DeveloperUserId, env.CompanyId, "SYSTEM_DEVELOPER");
                await SetThemeActionGrantAsync(
                    revokeDb,
                    devHttp,
                    host.Services.GetRequiredService<INavigationCacheSignal>(),
                    env.DeveloperUserId,
                    env.SuperAdminRoleId,
                    true,
                    false);
            }

            var paramHtml = await client.GetStringAsync("/Dashboard/super-admin/module/system-parameter-setup?ParameterScope=global");
            Assert.Contains("Global System Parameters", paramHtml);
            Assert.DoesNotContain("data-theme-menu", paramHtml);
            Assert.DoesNotContain("data-theme-form", paramHtml);

            var forbiddenReq = new HttpRequestMessage(HttpMethod.Post, "/Theme")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrf,
                    ["theme"] = "brown"
                })
            };
            forbiddenReq.Headers.Add("Accept", "application/json");
            var forbiddenResp = await client.SendAsync(forbiddenReq);
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);

            await using var verifyDb = fixture.NewScopedContext(env.CompanyId);
            Assert.Equal("green", await new SystemThemeService(verifyDb).GetThemeAsync());
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [Fact]
    public async Task Sql_migration_212_and_213_are_idempotent_and_verify_cleanly()
    {
        var isolated = new SqlServerFixture();
        await isolated.InitializeAsync();
        try
        {
            await using var db = isolated.NewContext();
            await db.Database.ExecuteSqlRawAsync(
                "IF OBJECT_ID('dbo.hrms_setup_versions','U') IS NULL CREATE TABLE dbo.hrms_setup_versions(version_key varchar(150) PRIMARY KEY, applied_at datetimeoffset DEFAULT SYSDATETIMEOFFSET());");

            var globalParam = new Module
            {
                ModuleCode = "SYSTEM_PARAMETER_GLOBAL",
                ModuleName = "Global Settings",
                ModuleType = "PAGE",
                RouteSlug = "system-parameter-global",
                WorkspaceScope = "SYSTEM",
                DataScope = "COMPANY",
                IsActive = true
            };
            var legacyParam = new Module
            {
                ModuleCode = "SYSTEM_PARAMETER_SETUP",
                ModuleName = "System Parameter Setup",
                ModuleType = "PAGE",
                RouteSlug = "system-parameter-setup",
                WorkspaceScope = "SYSTEM",
                DataScope = "COMPANY",
                IsActive = false
            };
            var dev = new Role { RoleCode = "SYSTEM_DEVELOPER", RoleName = "System Developer", IsActive = true };
            var sa = new Role { RoleCode = "SUPER_ADMIN", RoleName = "Super Admin", IsActive = true };
            var custom = new Role { RoleCode = "CUSTOM_ROLE", RoleName = "Custom Role", IsActive = true };
            db.AddRange(globalParam, legacyParam, dev, sa, custom);
            await db.SaveChangesAsync();

            db.AddRange(
                new RoleModulePermission { RoleId = dev.Id, ModuleId = globalParam.Id, CompanyId = null, CanView = true, CanEdit = true },
                new RoleModulePermission { RoleId = sa.Id, ModuleId = globalParam.Id, CompanyId = null, CanView = true, CanEdit = true },
                new RoleModulePermission { RoleId = custom.Id, ModuleId = globalParam.Id, CompanyId = null, CanView = true, CanEdit = true });
            await db.SaveChangesAsync();

            var root = ModuleAuditNavigationMigrationTests.Root();
            var migrationSql = await File.ReadAllTextAsync(Path.Combine(root, "Database/212_SystemThemePermissionAction.sql"));
            var verifySql = await File.ReadAllTextAsync(Path.Combine(root, "Database/213_VerifySystemThemePermissionAction.sql"));

            // Run migration twice to prove idempotency.
            await db.Database.ExecuteSqlRawAsync(migrationSql);
            await db.Database.ExecuteSqlRawAsync(migrationSql);
            await db.Database.ExecuteSqlRawAsync(verifySql);

            var action = await db.ModuleActions.AsNoTracking()
                .SingleAsync(a => a.ModuleId == globalParam.Id && a.ActionCode == "theme.manage");
            Assert.True(action.IsActive);
            Assert.Single(await db.ModuleActions.AsNoTracking()
                .Where(a => a.ModuleId == legacyParam.Id && a.ActionCode == "theme.manage")
                .ToListAsync());

            Assert.True(await db.RoleModuleActionPermissions.AsNoTracking()
                .AnyAsync(p => p.CompanyId == null && p.RoleId == dev.Id && p.ModuleActionId == action.Id && p.IsAllowed));
            Assert.True(await db.RoleModuleActionPermissions.AsNoTracking()
                .AnyAsync(p => p.CompanyId == null && p.RoleId == sa.Id && p.ModuleActionId == action.Id && p.IsAllowed));
            Assert.False(await db.RoleModuleActionPermissions.AsNoTracking()
                .AnyAsync(p => p.RoleId == custom.Id && p.ModuleActionId == action.Id));

            // Revoke SUPER_ADMIN and re-run 212 -> SYSTEM_THEME_PERMISSION_V1 prevents re-granting revoked permission.
            await db.RoleModuleActionPermissions
                .Where(p => p.RoleId == sa.Id && p.ModuleActionId == action.Id)
                .ExecuteDeleteAsync();
            await db.Database.ExecuteSqlRawAsync(migrationSql);

            Assert.False(await db.RoleModuleActionPermissions.AsNoTracking()
                .AnyAsync(p => p.RoleId == sa.Id && p.ModuleActionId == action.Id));
        }
        finally
        {
            await isolated.DisposeAsync();
        }
    }
}
