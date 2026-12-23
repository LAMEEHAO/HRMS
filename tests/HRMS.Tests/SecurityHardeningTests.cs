using System.Security.Claims;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Pages.Leave.LeaveSetup;
using HrmsLogin.Pages.Payroll;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace HRMS.Tests;

public sealed class SecurityHardeningTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Sign_in_failure_lock_expires_and_permanent_locks_remain()
    {
        const string email = "temporary-lock@example.test";
        const string password = "Old-Passw0rd!x";
        var id = await fixture.AddUserAsync(email, password);
        var manuallyLocked = await fixture.AddUserAsync("manual-lock@example.test", password, lockedAt: DateTimeOffset.UtcNow.AddDays(-1));
        await using var db = fixture.NewContext();
        var auth = new AuthenticationService(db, SqlServerFixture.Hasher,
            Options.Create(new AuthenticationOptions { MaximumFailedAttempts = 2 }));

        Assert.False((await auth.AuthenticateAsync(email, "wrong", null, default)).Succeeded);
        Assert.False((await auth.AuthenticateAsync(email, "wrong", null, default)).Succeeded);
        var locked = await fixture.GetUserAsync(id);
        Assert.Null(locked.LockedAt);
        Assert.True(locked.LoginFailureLockedUntil > DateTimeOffset.UtcNow);
        Assert.False((await auth.AuthenticateAsync(email, password, null, default)).Succeeded);
        Assert.False((await auth.AuthenticateAsync("manual-lock@example.test", password, null, default)).Succeeded);

        var expired = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.Users.Where(x => x.Id == id)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.LoginFailureLockedUntil, expired));
        Assert.False((await auth.AuthenticateAsync(email, "wrong", null, default)).Succeeded);
        Assert.Equal(1, (await fixture.GetUserAsync(id)).FailedLoginAttempts);
        Assert.True((await auth.AuthenticateAsync(email, password, null, default)).Succeeded);
        var signedIn = await fixture.GetUserAsync(id);
        Assert.Null(signedIn.LoginFailureLockedUntil);
        Assert.Equal(0, signedIn.FailedLoginAttempts);
        Assert.NotNull((await fixture.GetUserAsync(manuallyLocked)).LockedAt);
    }

    [Fact]
    public async Task Payroll_setup_denies_missing_rights_and_company_saves_leave_shared_settings_intact()
    {
        await using var db = fixture.NewContext();
        if (!await db.PayrollSetup.AnyAsync(x => x.SettingsCompanyId == null))
        {
            db.PayrollSetup.Add(new PayrollSetup { EpfEmployeeRate = .11m });
            await db.SaveChangesAsync();
        }

        var employer = new Company { CompanyCode = "TEST-PAY", CompanyName = "Payroll isolation", CreatedAt = DateTimeOffset.UtcNow };
        db.Companies.Add(employer);
        await db.SaveChangesAsync();
        var company = employer.Id;
        var http = new DefaultHttpContext();
        var navigation = new NotificationTests.TestNavigation { Allowed = false, OnlyModule = "payroll-setup" };
        var page = new PayrollSetupModel(db, new HrmsAuditWriter(db, new HttpContextAccessor { HttpContext = http }), navigation)
        {
            PageContext = new PageContext(new ActionContext(http, new RouteData(), new PageActionDescriptor())),
            TempData = new TempDataDictionary(http, new NoTempData())
        };

        Assert.IsType<ChallengeResult>(await page.OnGetAsync(null));
        Assert.IsType<ChallengeResult>(await page.OnPostSaveAsync("epf"));
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "123"), new Claim(CompanyClaims.CompanyId, company.ToString())], "test"));
        Assert.IsType<ForbidResult>(await page.OnGetAsync(null));
        Assert.IsType<ForbidResult>(await page.OnPostSaveAsync("epf"));

        navigation.Allowed = true;
        navigation.Edit = false;
        Assert.IsType<PageResult>(await page.OnGetAsync(null));
        Assert.False(page.CanEdit);
        Assert.IsType<ForbidResult>(await page.OnPostSaveAsync("epf"));

        navigation.Edit = true;
        page.Input.EpfEmployeeRate = .12m;
        var saved = await page.OnPostSaveAsync("epf");
        Assert.True(saved is RedirectToPageResult, page.TempData["Error"]?.ToString());
        Assert.Equal(.12m, (await PayrollSettings.LoadAsync(db, company))!.EpfEmployeeRate);
        Assert.Equal(.11m, (await PayrollSettings.LoadAsync(db, company + 1))!.EpfEmployeeRate);
        Assert.Equal(.11m, (await db.PayrollSetup.SingleAsync(x => x.SettingsCompanyId == null)).EpfEmployeeRate);

        page.Input.TabungHajiEnabled = true;
        Assert.IsType<RedirectToPageResult>(await page.OnPostSaveAsync("tabunghaji"));
        Assert.True((await PayrollSettings.LoadAsync(db, company))!.TabungHajiEnabled);
        Assert.False((await db.PayrollSetup.SingleAsync(x => x.SettingsCompanyId == null)).TabungHajiEnabled);
    }

    [Fact]
    public async Task Leave_balance_rights_do_not_grant_leave_type_access()
    {
        var http = new DefaultHttpContext();
        var context = new PageContext(new ActionContext(http, new RouteData(), new PageActionDescriptor()));
        var navigation = new NotificationTests.TestNavigation
        {
            OnlyModule = "employee-leave-balances",
            AllowedActions = new HashSet<string> { "leave.emp_leave_bal" }
        };
        var page = new LeaveSetupModel(null!, null!, null!, null!, null!, navigation) { PageContext = context, Tab = "types" };
        var handler = new PageHandlerExecutingContext(context, [], null, new Dictionary<string, object?>(), page);

        await page.OnPageHandlerExecutionAsync(handler,
            () => Task.FromResult(new PageHandlerExecutedContext(context, [], null, page)));

        Assert.True(page.CanEditBalances);
        Assert.False(page.CanEditTypes);
        Assert.IsType<ForbidResult>(await page.OnGetAsync());
        Assert.IsType<ForbidResult>(await page.OnPostSaveAsync());
        Assert.IsType<ForbidResult>(await page.OnPostDeleteAsync(1));

        navigation.AllowedActions = new HashSet<string>();
        await page.OnPageHandlerExecutionAsync(handler,
            () => Task.FromResult(new PageHandlerExecutedContext(context, [], null, page)));
        Assert.IsType<ForbidResult>(await page.OnPostGenerateAsync(2026));
    }

    [Fact]
    public async Task Hardening_migration_can_be_rerun_and_preserves_legacy_settings()
    {
        await using var db = fixture.NewContext();
        var shared = await db.PayrollSetup.SingleOrDefaultAsync(x => x.SettingsCompanyId == null);
        if (shared is null)
        {
            shared = new PayrollSetup { EpfEmployeeRate = .11m };
            db.PayrollSetup.Add(shared);
            await db.SaveChangesAsync();
        }
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("""
            DELETE FROM dbo.PayrollSetup WHERE SettingsCompanyId IS NOT NULL;
            ALTER TABLE dbo.PayrollSetup DROP CONSTRAINT FK_PayrollSetup_companies_SettingsCompanyId;
            DROP INDEX IX_PayrollSetup_SettingsCompanyId ON dbo.PayrollSetup;
            ALTER TABLE dbo.PayrollSetup DROP COLUMN SettingsCompanyId;
            ALTER TABLE dbo.users DROP COLUMN login_failure_locked_until;
            """);
        try
        {
            var root = ModuleAuditNavigationMigrationTests.Root();
            var migration = await File.ReadAllTextAsync(Path.Combine(root, "Database/Payroll/173_PayrollSettingsAndLoginHardening.sql"));
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => db.Database.ExecuteSqlRawAsync(migration));
            await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApprovePayrollSettingsAndLoginHardening', @value=1;");
            await db.Database.ExecuteSqlRawAsync(migration);
            await db.Database.ExecuteSqlRawAsync(migration);
            await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root, "Database/Payroll/174_VerifyPayrollSettingsAndLoginHardening.sql")));
            var preserved = await db.PayrollSetup.AsNoTracking().SingleAsync(x => x.Id == shared.Id);
            Assert.Null(preserved.SettingsCompanyId);
            Assert.Equal(shared.EpfEmployeeRate, preserved.EpfEmployeeRate);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}

public sealed class LearningMarkdownSecurityTests
{
    [Theory]
    [InlineData("[click](javascript:alert%281%29)")]
    [InlineData("[click](jav&#x61;script:alert%281%29)")]
    [InlineData("![image](data:image/svg+xml,evil)")]
    [InlineData("[click][bad]\n\n[bad]: vbscript:alert%281%29")]
    public void Disallowed_destinations_are_neutralized(string markdown)
    {
        var html = LearningMarkdownRenderer.RenderToHtml(markdown);
        Assert.Contains("=\"#\"", html);
    }

    [Theory]
    [InlineData("[handbook](/learning/handbook)", "/learning/handbook")]
    [InlineData("[course](https://example.test/course)", "https://example.test/course")]
    [InlineData("<https://example.test/course>", "https://example.test/course")]
    public void Supported_destinations_still_render(string markdown, string url)
    {
        Assert.Contains($"href=\"{url}\"", LearningMarkdownRenderer.RenderToHtml(markdown));
    }
}
