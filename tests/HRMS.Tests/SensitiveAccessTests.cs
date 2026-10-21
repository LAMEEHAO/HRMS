using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class SensitiveAccessTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private const string Secret = "TEST-EPF-928173";
    private static PersonalDataProtector Protector(IDataProtectionProvider? provider = null) =>
        PersonalDataProtector.CreateForStandaloneVerifier(provider ?? new EphemeralDataProtectionProvider(), new TestEnvironment());

    [Fact]
    public void EncryptionRoundTripMissingAndUnavailableKeysDoNotExposeCiphertext()
    {
        var provider = new EphemeralDataProtectionProvider();
        var first = Protector(provider); var anotherInstance = Protector(provider);
        var ciphertext = first.Encrypt(Secret)!;
        Assert.DoesNotContain(Secret, System.Text.Encoding.UTF8.GetString(ciphertext));
        Assert.Equal(Secret, anotherInstance.DecryptForAuthorizedView(ciphertext));
        Assert.Equal("Not provided", first.DecryptForAuthorizedView(null));
        Assert.Contains("unavailable", Protector().DecryptForAuthorizedView(ciphertext));
        Assert.Contains("unavailable", first.DecryptForAuthorizedView(new byte[] { 1, 2, 3 }));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task DirectoryRevealRequiresBothViewAndSensitive(bool view, bool sensitive)
    {
        await using var db = fixture.NewContext();
        var seed = await SeedAsync(db); var nav = new TestNavigation(view, sensitive);
        var model = Directory(db, nav, seed, Protector());
        Assert.IsType<ForbidResult>(await model.OnPostRevealSensitiveAsync("hr-manager", "company", seed.Employee.Id, default));
        Assert.False(model.SensitiveRevealed);
        Assert.DoesNotContain(Secret, model.ProtectedValue(Protector().Encrypt(Secret)));
        Assert.Equal("no-store, private", model.Response.Headers.CacheControl.ToString());
        Assert.False(await db.AuditLogs.AnyAsync(a => a.EntityId == seed.Employee.Id && a.EntityType == "EmployeeSensitiveView"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DirectoryRevealIsAuditedAndDoesNotGrantEditOrExport(bool edit)
    {
        await using var db = fixture.NewContext();
        if (edit) await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.hrms_employee_integrity_issues') IS NULL
            EXEC('CREATE VIEW dbo.hrms_employee_integrity_issues AS SELECT CAST(0 AS bigint) employee_id, CAST(0 AS bigint) company_id, CAST('''' AS nvarchar(50)) issue_code, CAST('''' AS nvarchar(200)) issue WHERE 1=0');
            """);
        var seed = await SeedAsync(db); var protector = Protector();
        var encrypted = protector.Encrypt(Secret);
        db.EmployeeStatutoryProfiles.Add(new EmployeeStatutoryProfile { EmployeeId = seed.Employee.Id, EncryptedEpfNumber = encrypted, CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var nav = new TestNavigation(true, true, edit);
        var masked = Directory(db, nav, seed, protector);
        Assert.IsType<PageResult>(await masked.OnGetAsync("hr-manager", "company", "details", seed.Employee.Id, default));
        Assert.DoesNotContain(Secret, masked.ProtectedValue(masked.StatutoryProfile!.EncryptedEpfNumber));
        var revealed = Directory(db, nav, seed, protector);
        Assert.IsType<PageResult>(await revealed.OnPostRevealSensitiveAsync("hr-manager", "company", seed.Employee.Id, default));
        Assert.Equal(Secret, revealed.ProtectedValue(revealed.StatutoryProfile!.EncryptedEpfNumber));
        Assert.Equal(edit, revealed.CanEdit); Assert.False(revealed.CanExport);
        Assert.IsType<ForbidResult>(await Directory(db, nav, seed, protector).OnGetExportPdfAsync("hr-manager", "company", default));
        var entry = await db.AuditLogs.SingleAsync(a => a.EntityId == seed.Employee.Id && a.EntityType == "EmployeeSensitiveView");
        Assert.Equal(seed.User.Id, entry.UserId); Assert.Equal(seed.Company.Id, entry.CompanyId);
        Assert.DoesNotContain(Secret, entry.MetadataJson!); Assert.DoesNotContain(Secret, entry.ActionDescription!);
        Assert.Equal(encrypted, (await db.EmployeeStatutoryProfiles.AsNoTracking().SingleAsync(p => p.EmployeeId == seed.Employee.Id)).EncryptedEpfNumber);
        var fresh = Directory(db, nav, seed, protector);
        Assert.IsType<PageResult>(await fresh.OnGetAsync("hr-manager", "company", "details", seed.Employee.Id, default));
        Assert.False(fresh.SensitiveRevealed);
    }

    [Fact]
    public async Task DirectoryRevealCannotCrossCompanyOrRevealTeamOrSelfScope()
    {
        await using var db = fixture.NewContext(); var seed = await SeedAsync(db); var foreign = await SeedAsync(db);
        var protector = Protector();
        Assert.IsType<NotFoundResult>(await Directory(db, new(true, true), seed, protector).OnPostRevealSensitiveAsync("hr-manager", "company", foreign.Employee.Id, default));
        Assert.IsType<ForbidResult>(await Directory(db, new(true, true), seed, protector).OnPostRevealSensitiveAsync("hr-manager", "team", seed.Employee.Id, default));
        Assert.IsType<ForbidResult>(await Directory(db, new(true, true, dataScope: "SELF"), seed, protector).OnPostRevealSensitiveAsync("hr-manager", "company", seed.Employee.Id, default));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OwnProfileUsesSectionSensitivePermissionAndResetsAfterNavigation(bool view, bool sensitive)
    {
        await using var db = fixture.NewContext(); var seed = await SeedAsync(db); var protector = Protector();
        db.EmployeeStatutoryProfiles.Add(new EmployeeStatutoryProfile { EmployeeId = seed.Employee.Id, EncryptedEpfNumber = protector.Encrypt(Secret), CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var nav = new TestNavigation(view, sensitive);
        var model = Profile(db, nav, seed, protector);
        var result = await model.OnPostRevealSensitiveAsync("hr-manager", "statutory", default);
        if (view && sensitive)
        {
            Assert.IsType<PageResult>(result);
            Assert.Equal(Secret, model.ProtectedValue(model.StatutoryProfile!.EncryptedEpfNumber));
            var fresh = Profile(db, nav, seed, protector);
            Assert.IsType<PageResult>(await fresh.OnGetAsync("hr-manager", "statutory", default));
            Assert.DoesNotContain(Secret, fresh.ProtectedValue(fresh.StatutoryProfile!.EncryptedEpfNumber));
        }
        else { Assert.IsType<ForbidResult>(result); Assert.False(model.SensitiveRevealed); }
    }

    [Fact]
    public async Task OverlappingGroupsCombineOnlyViewableSameCompanyGrants()
    {
        await using var db = fixture.NewContext(); var seed = await SeedAsync(db);
        var code = Guid.NewGuid().ToString("N"); var now = DateTimeOffset.UtcNow;
        var viewer = new Role { RoleCode = "VIEW_" + code, RoleName = "Viewer", IsActive = true, CreatedAt = now };
        var sensitive = new Role { RoleCode = "SENS_" + code, RoleName = "Sensitive", IsActive = true, CreatedAt = now };
        var module = new Module { ModuleCode = "TEST_" + code, ModuleName = "Employee List", ModuleType = "PAGE", RouteSlug = "employee-list",
            WorkspaceScope = "COMPANY", DataScope = "COMPANY", IsSensitive = true, IsActive = true, CreatedAt = now };
        db.AddRange(viewer, sensitive, module); await db.SaveChangesAsync();
        db.UserRoles.AddRange(new UserRole { UserId = seed.User.Id, RoleId = viewer.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) },
            new UserRole { UserId = seed.User.Id, RoleId = sensitive.Id, ValidFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) });
        var grant = new RoleModulePermission { RoleId = sensitive.Id, ModuleId = module.Id, CompanyId = seed.Company.Id, CanView = false, CanViewSensitive = true };
        db.RoleModulePermissions.AddRange(grant, new RoleModulePermission { RoleId = viewer.Id, ModuleId = module.Id, CompanyId = seed.Company.Id, CanView = true });
        await db.SaveChangesAsync();
        using var cache = new MemoryCache(new MemoryCacheOptions()); var http = Context(seed); var signal = new NavigationCacheSignal();
        var nav = new NavigationPermissionService(db, new RoleDashboardCatalog(), cache, signal,
            Options.Create(new NavigationOptions { DatabaseDriven = true, CacheSeconds = 0, BypassRoleCodes = [] }), NullLogger<NavigationPermissionService>.Instance, http);
        Assert.False((await nav.GetModuleAccessAsync(http.HttpContext!.User, "employee-list"))!.CanViewSensitive);
        grant.CanView = true; await db.SaveChangesAsync(); signal.Invalidate();
        Assert.True((await nav.GetModuleAccessAsync(http.HttpContext.User, "employee-list"))!.CanViewSensitive);
        grant.CompanyId = seed.Company.Id + 5000; await db.SaveChangesAsync(); signal.Invalidate();
        Assert.False((await nav.GetModuleAccessAsync(http.HttpContext.User, "employee-list"))!.CanViewSensitive);
    }

    private sealed record Seed(Company Company, Employee Employee, UserAccount User);
    private async Task<Seed> SeedAsync(HrmsDbContext db)
    {
        var code = Guid.NewGuid().ToString("N")[..10]; var now = DateTimeOffset.UtcNow;
        var company = new Company { CompanyCode = code, CompanyName = "Test company", IsActive = true, CreatedAt = now };
        db.Companies.Add(company); await db.SaveChangesAsync();
        var branch = new BranchSite { CompanyId = company.Id, SiteCode = code, SiteName = "Test site", CreatedAt = now };
        var dept = new Department { CompanyId = company.Id, DepartmentCode = code, DepartmentName = "Test department", CreatedAt = now };
        var grade = new JobGrade { GradeCode = code, GradeName = "Test grade", CreatedAt = now };
        db.AddRange(branch, dept, grade); await db.SaveChangesAsync();
        var position = new Position { CompanyId = company.Id, DepartmentId = dept.Id, PositionCode = code, PositionTitle = "Test position", CreatedAt = now };
        db.Positions.Add(position); await db.SaveChangesAsync();
        var employee = new Employee { CompanyId = company.Id, BranchId = branch.Id, DepartmentId = dept.Id, PositionId = position.Id, JobGradeId = grade.Id,
            EmployeeNo = code, FullName = "Synthetic test employee", IsActive = true, DateOfJoining = DateOnly.FromDateTime(DateTime.UtcNow), CreatedAt = now };
        db.Employees.Add(employee); await db.SaveChangesAsync();
        var user = new UserAccount { Email = code + "@test.local", PasswordHash = "unused-test-hash", EmployeeId = employee.Id, IsActive = true, CreatedAt = now };
        db.Users.Add(user); await db.SaveChangesAsync(); return new(company, employee, user);
    }

    private static FixedContext Context(Seed seed) => new() { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
        new Claim(ClaimTypes.NameIdentifier, seed.User.Id.ToString()), new Claim(ClaimTypes.Role, "HR_MANAGER"),
        new Claim(CompanyClaims.CompanyId, seed.Company.Id.ToString()), new Claim("employee_id", seed.Employee.Id.ToString()) }, "test")) } };

    private static EmployeeListModel Directory(HrmsDbContext db, TestNavigation nav, Seed seed, PersonalDataProtector protector)
    {
        var http = Context(seed); var company = new CurrentCompanyContext(http); var audit = new HrmsAuditWriter(db, http);
        var parameters = new SystemParameterService(db, company); var time = new CompanyTimeService(db, company);
        return new(db, new RoleDashboardCatalog(), nav, parameters, audit, new EmployeeLifecycleService(db, audit, http, company, parameters, time),
            new AddEmployeeAccessService(nav), new AccountAdministrationService(db, nav, company, time, audit), protector, null, new ShiftAssignmentService(db,audit))
            { PageContext = new PageContext { HttpContext = http.HttpContext! } };
    }

    private static MyProfileModel Profile(HrmsDbContext db, TestNavigation nav, Seed seed, PersonalDataProtector protector)
    {
        var http = Context(seed); var company = new CurrentCompanyContext(http);
        return new(db, nav, new RoleDashboardResolver(new RoleDashboardCatalog()), new HrmsAuditWriter(db, http),
            new SystemParameterService(db, company), new TestEnvironment(), company, new CompanyTimeService(db, company), protector)
            { PageContext = new PageContext { HttpContext = http.HttpContext! } };
    }

    private sealed class FixedContext : IHttpContextAccessor { public HttpContext? HttpContext { get; set; } }
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
    private sealed class TestNavigation(bool view, bool sensitive, bool edit = false, string dataScope = "COMPANY") : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? roleCode) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult(new RoleDashboardCatalog().FindByRoleCode("HR_MANAGER"));
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken cancellationToken = default) => Task.FromResult<ModuleAccess?>(
            view && slug is "employee-list" or "team-employee-list" or "my-statutory-information"
                ? new ModuleAccess(1, "TEST", "Test", slug!, "Test", false, edit, false, false, false, sensitive, dataScope) : null);
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }
}
