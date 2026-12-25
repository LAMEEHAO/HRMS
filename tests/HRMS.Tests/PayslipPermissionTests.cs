using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Pages.Payroll;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class PayslipPermissionTests
{
    [Fact]
    public async Task Missing_view_permission_blocks_every_payslip_handler()
    {
        await using var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().Options);
        var page = PayslipTestPage.Create(db, view: false, sensitive: false, export: false);

        Assert.IsType<ForbidResult>(await page.OnGetAsync(default));
        Assert.IsType<ForbidResult>(await page.OnGetDetailsAsync(1, default));
        Assert.IsType<ForbidResult>(await page.OnGetDownloadPdfAsync(1, default));
        Assert.IsType<ForbidResult>(await page.OnPostGeneratePayslipAsync(default));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task View_and_export_flags_follow_the_grants(bool sensitive, bool export)
    {
        await using var db = new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().Options);
        // A login without an employee link exercises the permission checks without a SQL provider.
        var page = PayslipTestPage.Create(db, view: true, sensitive: sensitive, export: export, userId: null);

        Assert.IsType<PageResult>(await page.OnGetAsync(default));
        Assert.Equal(sensitive, page.CanViewAmounts);
        Assert.Equal(sensitive && export, page.CanDownload);
        var details = await page.OnGetDetailsAsync(1, default);
        var pdf = await page.OnGetDownloadPdfAsync(1, default);
        Assert.IsType(sensitive ? typeof(NotFoundResult) : typeof(ForbidResult), details);
        Assert.IsType(sensitive && export ? typeof(NotFoundResult) : typeof(ForbidResult), pdf);
    }
}

internal static class PayslipTestPage
{
    public static PayslipModel Create(HrmsDbContext db, bool view = true, bool sensitive = true,
        bool export = true, long? userId = 1, long companyId = 1)
    {
        var claims = new List<Claim> { new(CompanyClaims.CompanyId, companyId.ToString()) };
        if (userId is long id) claims.Add(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        var access = view ? new ModuleAccess(1, "MY_PAYSLIP", "My Payslip", "my-payslip", "My Space",
            false, false, false, false, export, sensitive, "OWN") : null;
        return new PayslipModel(db, null!, new EphemeralDataProtectionProvider(), new Navigation(access))
        {
            PageContext = new PageContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new TestTempData())
        };
    }

    private sealed class Navigation(ModuleAccess? access) : INavigationPermissionService
    {
        public bool IsDatabaseDriven => true;
        public IReadOnlyList<string> SystemRoleCodes => [];
        public bool IsSystemRoleCode(string? roleCode) => false;
        public Task<bool> IsSystemAccountAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(false);
        public Task<RoleDashboardDefinition?> GetDefinitionAsync(ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<RoleDashboardDefinition?>(null);
        public Task<ModuleAccess?> GetModuleAccessAsync(ClaimsPrincipal user, string? slug, CancellationToken ct = default) =>
            Task.FromResult(slug == "my-payslip" ? access : null);
        public Task<IReadOnlyDictionary<long, ModuleAccess>?> GetEffectiveAccessByModuleIdAsync(
            ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, ModuleAccess>?>(null);
    }

    private sealed class TestTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }
}
