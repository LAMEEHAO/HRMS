using System.Net;
using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

var config = new ConfigurationBuilder()
    .AddUserSecrets("lameehao-hrms-personal-development")
    .AddEnvironmentVariables()
    .Build();
var connection =
    config.GetConnectionString("HRMS") ?? throw new Exception("Configure ConnectionStrings:HRMS.");
if (new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connection).InitialCatalog != "HRMS")
    throw new Exception("Use HRMS.");
await using var db = new HrmsDbContext(
    new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(connection).Options
);
var companyId = await db
    .Companies.Where(c => c.DeletedAt == null && c.IsActive)
    .OrderBy(c => c.Id)
    .Select(c => c.Id)
    .FirstAsync();
var actor = await (
    from u in db.Users
    join ur in db.UserRoles on u.Id equals ur.UserId
    join r in db.Roles on ur.RoleId equals r.Id
    where r.RoleCode == "SYSTEM_DEVELOPER" && u.DeletedAt == null && u.IsActive
    select u.Id
).FirstAsync();
var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
http.HttpContext.User = new ClaimsPrincipal(
    new ClaimsIdentity(
        new[]
        {
            new Claim(ClaimTypes.NameIdentifier, actor.ToString()),
            new Claim(ClaimTypes.Role, "SYSTEM_DEVELOPER"),
            new Claim("company_id", companyId.ToString()),
        },
        "Test"
    )
);
var company = new CurrentCompanyContext(http);
var time = new CompanyTimeService(db, company);
var nav = new NavigationPermissionService(
    db,
    new RoleDashboardCatalog(),
    new MemoryCache(new MemoryCacheOptions()),
    new NavigationCacheSignal(),
    Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0 }),
    NullLogger<NavigationPermissionService>.Instance,
    http,
    time
);
var service = new AssetService(db, nav, http, company, time);
var today = await time.GetTodayAsync();
var passed = 0;
void Check(bool condition, string name)
{
    if (!condition)
        throw new Exception(name);
    Console.WriteLine("PASS " + name);
    passed++;
}
foreach (
    var section in AssetService.Sections.Keys.Where(k => k != "my-assets" && k != "team-assets")
)
{
    Check(
        await nav.GetModuleAccessAsync(http.HttpContext.User, section) != null,
        "Module access: " + section
    );
    var page = new AssetsModel(db, service, nav, time)
    {
        Section = section,
        PageContext = new PageContext { HttpContext = http.HttpContext },
    };
    Check(
        await page.OnGetAsync("system-developer", null, default) is PageResult,
        "Page queries: " + section
    );
}
await using var tx = await db.Database.BeginTransactionAsync(
    System.Data.IsolationLevel.Serializable
);
try
{
    async Task<AssetInput> Current(long id) =>
        new()
        {
            Id = id,
            Date = today,
            RowVersion = Convert.ToBase64String(
                await db.Set<CompanyAsset>()
                    .AsNoTracking()
                    .Where(a => a.Id == id)
                    .Select(a => a.RowVersion)
                    .SingleAsync()
            ),
        };
    async Task Reject(string section, string action, AssetInput input, string name)
    {
        var savepoint = "test" + Guid.NewGuid().ToString("N")[..24];
        await tx.CreateSavepointAsync(savepoint);
        try
        {
            await service.SaveAsync(section, action, input, default);
            throw new Exception("Expected rejection: " + name);
        }
        catch (Exception ex) when (ex is AssetRuleException or UnauthorizedAccessException)
        {
            Check(true, name);
        }
        finally
        {
            await tx.RollbackToSavepointAsync(savepoint);
            db.ChangeTracker.Clear();
        }
    }
    var category = await service.SaveAsync(
        "asset-setup",
        "category",
        new AssetInput { Name = "Asset verification " + Guid.NewGuid().ToString("N") },
        default
    );
    Check(category > 0, "Create category");
    var id = await service.SaveAsync(
        "assets",
        "create",
        new AssetInput
        {
            Name = "Verification laptop",
            CategoryId = category,
            PurchaseDate = today,
            PurchaseCost = 1500,
        },
        default
    );
    Check(
        await db.Set<CompanyAsset>()
            .AnyAsync(a => a.Id == id && a.Status == "AVAILABLE" && a.Code.StartsWith("AST-")),
        "Create asset with generated code"
    );
    var original = await Current(id);
    var edit = await Current(id);
    edit.Name = "Updated verification laptop";
    edit.CategoryId = category;
    await service.SaveAsync("assets", "edit", edit, default);
    original.Name = "Stale edit";
    original.CategoryId = category;
    await Reject("assets", "edit", original, "Reject stale row version");
    var staff = await db
        .Employees.Where(e =>
            e.CompanyId == companyId
            && e.IsActive
            && e.DeletedAt == null
            && e.DateOfJoining <= today
        )
        .OrderBy(e => e.Id)
        .Take(2)
        .ToListAsync();
    Check(staff.Count == 2, "Two eligible employees available for test");
    var assign = await Current(id);
    assign.EmployeeId = staff[0].Id;
    assign.Condition = "Good, charger included";
    assign.ExpectedReturnDate = today.AddDays(7);
    await service.SaveAsync("asset-assignments", "assign", assign, default);
    Check(
        await db.Set<CompanyAsset>().AnyAsync(a => a.Id == id && a.Status == "ASSIGNED"),
        "Assign asset"
    );
    assign = await Current(id);
    assign.EmployeeId = staff[1].Id;
    assign.Condition = "Good";
    await Reject("asset-assignments", "assign", assign, "Reject simultaneous assignment");
    await Reject("assets", "archive", await Current(id), "Reject removal of assigned asset");
    var start = await Current(id);
    start.MaintenanceType = "Repair";
    start.Notes = "Test";
    await Reject("asset-maintenance", "maintain", start, "Reject maintenance until return");
    var ret = await Current(id);
    ret.Condition = "Good";
    ret.Date = today.AddDays(-1);
    await Reject("asset-assignments", "return", ret, "Reject return before assignment");
    ret.Date = today;
    await service.SaveAsync("asset-assignments", "return", ret, default);
    Check(
        await db.Set<AssetAssignment>()
            .AnyAsync(a => a.AssetId == id && a.ReturnDate == today && a.ReceivedBy == actor),
        "Return preserves assignment and receiving user"
    );
    assign = await Current(id);
    assign.EmployeeId = staff[1].Id;
    assign.Condition = "Good";
    await service.SaveAsync("asset-assignments", "assign", assign, default);
    Check(
        await db.Set<AssetAssignment>().CountAsync(a => a.AssetId == id) == 2,
        "Reassign preserves earlier employee history"
    );
    ret = await Current(id);
    ret.Condition = "Screen fault";
    ret.Outcome = "UNDER_MAINTENANCE";
    await service.SaveAsync("asset-assignments", "return", ret, default);
    Check(
        await db.Set<AssetMaintenance>().AnyAsync(m => m.AssetId == id && m.Status == "SCHEDULED"),
        "Damaged return opens maintenance"
    );
    start = await Current(id);
    start.Provider = "Verification service";
    await service.SaveAsync("asset-maintenance", "start", start, default);
    Check(
        await db.Set<AssetMaintenance>()
            .AnyAsync(m => m.AssetId == id && m.Status == "IN_PROGRESS"),
        "Start maintenance"
    );
    var complete = await Current(id);
    complete.Cost = 100;
    complete.Notes = "Screen repaired";
    await service.SaveAsync("asset-maintenance", "complete", complete, default);
    Check(
        await db.Set<CompanyAsset>().AnyAsync(a => a.Id == id && a.Status == "AVAILABLE"),
        "Complete maintenance restores availability"
    );
    start = await Current(id);
    start.MaintenanceType = "Inspection";
    start.Notes = "Routine inspection";
    await service.SaveAsync("asset-maintenance", "maintain", start, default);
    await service.SaveAsync("asset-maintenance", "cancel", await Current(id), default);
    Check(
        await db.Set<AssetMaintenance>().CountAsync(m => m.AssetId == id) == 2,
        "Cancel preserves maintenance history"
    );
    var status = await Current(id);
    status.Outcome = "RETIRED";
    status.Notes = "End of useful life";
    await service.SaveAsync("assets", "status", status, default);
    assign = await Current(id);
    assign.EmployeeId = staff[0].Id;
    assign.Condition = "Good";
    await Reject("asset-assignments", "assign", assign, "Reject assignment of retired asset");
    await Reject("assets", "archive", await Current(id), "Preserve retired asset history");
    status = await Current(id);
    status.Outcome = "AVAILABLE";
    status.Notes = "Approved return to service";
    await service.SaveAsync("assets", "status", status, default);
    var other = await db
        .Companies.Where(c => c.Id != companyId && c.DeletedAt == null)
        .Select(c => c.Id)
        .FirstAsync();
    var otherCategory = await db.Set<AssetCategory>()
        .Where(c => c.CompanyId == other)
        .Select(c => c.Id)
        .FirstAsync();
    await Reject(
        "assets",
        "create",
        new AssetInput { Name = "Invalid company", CategoryId = otherCategory },
        "Reject cross-company category"
    );
    http.HttpContext.User.FindFirst("company_id")!
        .Subject!.RemoveClaim(http.HttpContext.User.FindFirst("company_id")!);
    ((ClaimsIdentity)http.HttpContext.User.Identity!).AddClaim(
        new Claim("company_id", other.ToString())
    );
    Check(
        !await service.VisibleAssets(null).AnyAsync(a => a.Id == id),
        "Company switch isolates inventory"
    );
    await Reject("assets", "edit", edit, "Reject cross-company asset mutation");
    ((ClaimsIdentity)http.HttpContext.User.Identity!).RemoveClaim(
        http.HttpContext.User.FindFirst("company_id")!
    );
    ((ClaimsIdentity)http.HttpContext.User.Identity!).AddClaim(
        new Claim("company_id", companyId.ToString())
    );
    Check(
        await db.AuditLogs.AnyAsync(a => a.EntityType == "Asset" && a.EntityId == id),
        "Asset actions audited"
    );
    var page = new AssetsModel(db, service, nav, time)
    {
        Section = "assets",
        Mode = "view",
        PageContext = new PageContext { HttpContext = http.HttpContext },
    };
    Check(
        await page.OnGetAsync("system-developer", id, default) is PageResult
            && page.History.Count == 2
            && page.Maintenance.Count == 2,
        "Asset detail queries include full history"
    );
    var disposable = await service.SaveAsync(
        "assets",
        "create",
        new AssetInput { Name = "Unissued verification asset", CategoryId = category },
        default
    );
    await service.SaveAsync("assets", "archive", await Current(disposable), default);
    Check(
        await db.Set<CompanyAsset>().AnyAsync(a => a.Id == disposable && a.DeletedAt != null),
        "Removal sets deleted_at"
    );
    var normalUser = await (
        from u in db.Users
        join ur in db.UserRoles on u.Id equals ur.UserId
        join r in db.Roles on ur.RoleId equals r.Id
        join e in db.Employees on u.EmployeeId equals e.Id
        where
            r.RoleCode == "EMPLOYEE"
            && u.DeletedAt == null
            && u.IsActive
            && e.CompanyId == companyId
        select u
    ).FirstOrDefaultAsync();
    if (normalUser != null)
    {
        var admin = http.HttpContext.User;
        http.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, normalUser.Id.ToString()),
                        new Claim(ClaimTypes.Role, "EMPLOYEE"),
                        new Claim("employee_id", normalUser.EmployeeId!.Value.ToString()),
                        new Claim("company_id", companyId.ToString()),
                    },
                    "Test"
                )
            ),
        };
        var selfAccess = await nav.GetModuleAccessAsync(http.HttpContext.User, "my-assets");
        Check(selfAccess?.DataScope == "SELF", "Employee receives self-scoped asset page");
        Check(
            await nav.GetModuleAccessAsync(http.HttpContext.User, "assets") == null,
            "Employee cannot open company asset inventory"
        );
        var self = await service.EmployeeScopeAsync(selfAccess!, default);
        Check(
            self?.Count == 1 && self[0] == normalUser.EmployeeId,
            "SELF scope resolves signed-in employee only"
        );
        Check(
            !await service.VisibleAssets(self).AnyAsync(a => a.Id == id),
            "Unassigned company assets hidden from employee"
        );
        var selfPage = new AssetsModel(db, service, nav, time)
        {
            Section = "my-assets",
            PageContext = new PageContext { HttpContext = http.HttpContext },
        };
        Check(
            await selfPage.OnGetAsync("employee", null, default) is PageResult,
            "My Assets page renders for employee"
        );
        await Reject(
            "my-assets",
            "assign",
            new AssetInput { Id = id },
            "Employee cannot assign through a forged action"
        );
        http.HttpContext = new DefaultHttpContext { User = admin };
    }
    var managerUser = await (
        from u in db.Users
        join ur in db.UserRoles on u.Id equals ur.UserId
        join r in db.Roles on ur.RoleId equals r.Id
        join e in db.Employees on u.EmployeeId equals e.Id
        where
            r.RoleCode == "MANAGER_SUPERVISOR"
            && u.DeletedAt == null
            && u.IsActive
            && e.CompanyId == companyId
        select u
    ).FirstOrDefaultAsync();
    var teamActor = managerUser?.Id ?? actor;
    var teamEmployee = managerUser?.EmployeeId ?? normalUser!.EmployeeId;
    var adminUser = http.HttpContext.User;
    http.HttpContext = new DefaultHttpContext
    {
        User = new ClaimsPrincipal(
            new ClaimsIdentity(
                new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, teamActor.ToString()),
                    new Claim(ClaimTypes.Role, "MANAGER_SUPERVISOR"),
                    new Claim("employee_id", teamEmployee!.Value.ToString()),
                    new Claim("company_id", companyId.ToString()),
                },
                "Test"
            )
        ),
    };
    var teamPage = new AssetsModel(db, service, nav, time)
    {
        Section = "team-assets",
        PageContext = new PageContext { HttpContext = http.HttpContext },
    };
    Check(
        await teamPage.OnGetAsync("manager-supervisor", null, default) is PageResult,
        "Team Assets page renders for manager"
    );
    http.HttpContext = new DefaultHttpContext { User = adminUser };
    var module = await db.Modules.SingleAsync(m => m.RouteSlug == "assets" && m.DeletedAt == null);
    module.DeletedAt = DateTimeOffset.UtcNow;
    await db.SaveChangesAsync();
    http.HttpContext.Items.Clear();
    Check(
        await nav.GetModuleAccessAsync(http.HttpContext.User, "assets") == null,
        "Deleting module removes direct page access"
    );
    var definition = await nav.GetDefinitionAsync(http.HttpContext.User);
    Check(
        definition != null
            && !definition.Groups.SelectMany(g => g.Items).Any(i => i.Slug == "assets"),
        "Deleting module removes sidebar item"
    );
}
finally
{
    await tx.RollbackAsync();
    Console.WriteLine("All verification records rolled back; no employee records changed.");
}
Console.WriteLine($"{passed} checks passed.");
if (args.Contains("--http"))
{
    var services = new ServiceCollection();
    services.AddLogging();
    services
        .AddDataProtection()
        .SetApplicationName("HQHRMS")
        .AddKeyManagementOptions(o =>
            o.XmlRepository = new SqlDataProtectionKeyRepository(
                connection,
                "/Users/lameehao/HQHRMS/.data-protection"
            )
        );
    using var provider = services.BuildServiceProvider();
    var protection = provider
        .GetRequiredService<IDataProtectionProvider>()
        .CreateProtector(
            "Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware",
            "Cookies",
            "v2"
        );
    var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == actor);
    var currentCompany = await db.Companies.AsNoTracking().SingleAsync(c => c.Id == companyId);
    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, actor.ToString()),
        new(ClaimTypes.Role, "SYSTEM_DEVELOPER"),
        new(ClaimTypes.Email, user.Email),
        new("company_id", companyId.ToString()),
        new("company_name", currentCompany.CompanyName),
        new("company_code", currentCompany.CompanyCode),
    };
    if (user.EmployeeId.HasValue)
        claims.Add(new("employee_id", user.EmployeeId.Value.ToString()));
    var ticket = new AuthenticationTicket(
        new ClaimsPrincipal(new ClaimsIdentity(claims, "Cookies")),
        new AuthenticationProperties
        {
            IssuedUtc = DateTimeOffset.UtcNow,
            ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(5),
        },
        "Cookies"
    );
    var cookie = new TicketDataFormat(protection).Protect(ticket);
    var jar = new CookieContainer();
    var origin = new Uri(
        Environment.GetEnvironmentVariable("ASSET_CHECK_ORIGIN") ?? "http://localhost:7251"
    );
    jar.Add(origin, new Cookie("HRMS.Auth", cookie));
    using var client = new HttpClient(
        new HttpClientHandler { CookieContainer = jar, AllowAutoRedirect = false }
    )
    {
        BaseAddress = origin,
    };
    foreach (
        var section in AssetService.Sections.Keys.Where(s => s != "my-assets" && s != "team-assets")
    )
    {
        var response = await client.GetAsync(
            $"/Dashboard/system-developer/asset-management/{section}"
        );
        Check(response.StatusCode == HttpStatusCode.OK, "HTTP render: " + section);
        var body = await response.Content.ReadAsStringAsync();
        Check(body.Contains("asset-page"), "Asset markup: " + section);
    }
    foreach (var (section, mode) in new[] { ("assets", "create"), ("asset-setup", "category") })
    {
        var response = await client.GetAsync(
            $"/Dashboard/system-developer/asset-management/{section}?mode={mode}"
        );
        Check(response.StatusCode == HttpStatusCode.OK, "HTTP form: " + mode);
        var body = await response.Content.ReadAsStringAsync();
        Check(body.Contains("__RequestVerificationToken"), "Antiforgery token: " + mode);
        var token = System
            .Text.RegularExpressions.Regex.Match(
                body,
                "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\""
            )
            .Groups[1]
            .Value;
        Check(token.Length > 0, "Form token can be submitted: " + mode);
        var validation = await client.PostAsync(
            $"/Dashboard/system-developer/asset-management/{section}?mode={mode}",
            new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    { "__RequestVerificationToken", WebUtility.HtmlDecode(token) },
                    { "Input.Name", "" },
                }
            )
        );
        var validationBody = await validation.Content.ReadAsStringAsync();
        if (
            !validationBody.Contains(
                mode == "create" ? "Enter an asset name." : "Enter a category name."
            )
        )
            Console.WriteLine(
                "Validation response "
                    + validation.StatusCode
                    + ": "
                    + System
                        .Text.RegularExpressions.Regex.Match(
                            validationBody,
                            "<div[^>]*company-validation-summary[\\s\\S]*?</div>"
                        )
                        .Value
            );
        Check(
            validation.StatusCode == HttpStatusCode.OK
                && validationBody.Contains(
                    mode == "create" ? "Enter an asset name." : "Enter a category name."
                ),
            "POST reaches asset validation: " + mode
        );
        Check(
            !validationBody.Contains("RowVersion field is required"),
            "New form needs no row version: " + mode
        );
        var invalid = await client.PostAsync(
            $"/Dashboard/system-developer/asset-management/{section}?mode={mode}",
            new FormUrlEncodedContent(
                new Dictionary<string, string> { { "Input.Name", "Rejected request" } }
            )
        );
        Check(
            invalid.StatusCode == HttpStatusCode.BadRequest,
            "Reject POST without antiforgery: " + mode
        );
    }
    var redirect = await client.GetAsync("/Dashboard/system-developer/module/assets");
    Check(
        redirect.StatusCode == HttpStatusCode.Redirect
            && redirect.Headers.Location?.ToString().Contains("asset-management/assets") == true,
        "Sidebar route opens Assets"
    );
    foreach (var slug in new[] { "module-setup", "access-right-setup", "employee-list" })
    {
        var route = await client.GetAsync("/Dashboard/system-developer/module/" + slug);
        if (route.StatusCode == HttpStatusCode.Redirect && route.Headers.Location != null)
            route = await client.GetAsync(route.Headers.Location);
        Check(route.StatusCode == HttpStatusCode.OK, "Existing page smoke check: " + slug);
    }
    Console.WriteLine($"{passed} total checks passed including HTTP.");
}
