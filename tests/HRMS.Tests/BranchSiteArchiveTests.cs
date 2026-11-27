using System.Security.Claims;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Pages.Dashboard;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class BranchSiteArchiveTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private sealed class RequestAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class MemoryTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
        public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
    }

    private sealed record Harness(
        Company Company,
        BranchSite ActiveSite,
        BranchSite ArchivedSite,
        RequestAccessor Http,
        CurrentCompanyContext Current,
        NotificationTests.TestNavigation Nav,
        HrSetupWriteService Writer);

    private async Task<Harness> SeedAsync(HrmsDbContext db)
    {
        var prefix = "BS" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
        var now = DateTimeOffset.UtcNow;

        var company = new Company
        {
            CompanyCode = prefix,
            CompanyName = $"Branch Test Co {prefix}",
            IsActive = true,
            CreatedAt = now
        };
        db.Add(company);
        await db.SaveChangesAsync();

        var activeSite = new BranchSite
        {
            CompanyId = company.Id,
            SiteCode = $"{prefix}-HQ",
            SiteName = "Main Office",
            SiteType = "Head Office",
            IsHeadOffice = true,
            Address = "1 Jalan Test",
            Country = "Malaysia",
            State = "Selangor",
            City = "Petaling Jaya",
            Phone = "+60 3-1234 5678",
            Email = "hq@example.invalid",
            IsActive = true,
            CreatedAt = now
        };
        var archivedSite = new BranchSite
        {
            CompanyId = company.Id,
            SiteCode = $"{prefix}-OLD",
            SiteName = "Test Branch",
            SiteType = "Branch Office",
            Address = "2 Jalan Test",
            Country = "Malaysia",
            State = "Selangor",
            City = "Subang",
            Phone = "+60 3-1234 5679",
            Email = "old@example.invalid",
            IsActive = false,
            CreatedAt = now
        };
        db.AddRange(activeSite, archivedSite);
        await db.SaveChangesAsync();

        var actor = await fixture.AddUserAsync($"{prefix.ToLowerInvariant()}@example.invalid");
        db.Add(new UserCompanyAccess { UserId = actor, CompanyId = company.Id, IsDefault = true });
        await db.SaveChangesAsync();

        var http = new RequestAccessor
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, actor.ToString()),
                    new Claim(ClaimTypes.Role, "HR_MANAGER"),
                    new Claim(CompanyClaims.CompanyId, company.Id.ToString())
                ], "fixture"))
            }
        };
        var current = new CurrentCompanyContext(http);
        var nav = new NotificationTests.TestNavigation();
        var writer = new HrSetupWriteService(db, new HrmsAuditWriter(db, http), current);
        return new Harness(company, activeSite, archivedSite, http, current, nav, writer);
    }

    private static BranchSiteModel BuildPage(HrmsDbContext db, Harness h)
    {
        var catalog = new RoleDashboardCatalog();
        return new BranchSiteModel(
            db,
            catalog,
            new RoleDashboardResolver(catalog),
            h.Nav,
            new BranchSiteSchemaService(db),
            new SystemParameterService(db, h.Current),
            h.Writer,
            new CompanyTimeService(db, h.Current))
        {
            PageContext = new PageContext { HttpContext = h.Http.HttpContext! },
            TempData = new TempDataDictionary(h.Http.HttpContext!, new MemoryTempData())
        };
    }

    [Fact]
    public async Task Main_branch_list_hides_deactivated_sites_and_archive_restore_roundtrips_cleanly()
    {
        await using var db = fixture.NewContext();
        var h = await SeedAsync(db);

        // Main Active view excludes archived/deactivated site
        var mainPage = BuildPage(db, h);
        Assert.IsType<PageResult>(await mainPage.OnGetAsync("hr-manager", null, null, default));
        Assert.False(mainPage.IsArchivedView);
        Assert.Equal(2, mainPage.TotalSites);
        Assert.Equal(1, mainPage.ActiveSites);
        Assert.Equal(1, mainPage.InactiveSites);
        Assert.Single(mainPage.Sites);
        Assert.Equal(h.ActiveSite.Id, mainPage.Sites[0].Id);

        // Archived view shows only deactivated site
        var archivedPage = BuildPage(db, h);
        archivedPage.View = "archived";
        Assert.IsType<PageResult>(await archivedPage.OnGetAsync("hr-manager", null, null, default));
        Assert.True(archivedPage.IsArchivedView);
        Assert.Single(archivedPage.Sites);
        Assert.Equal(h.ArchivedSite.Id, archivedPage.Sites[0].Id);

        // Legacy ?Status=inactive still maps cleanly to Archived view
        var legacyPage = BuildPage(db, h);
        legacyPage.Status = "inactive";
        Assert.IsType<PageResult>(await legacyPage.OnGetAsync("hr-manager", null, null, default));
        Assert.True(legacyPage.IsArchivedView);
        Assert.Single(legacyPage.Sites);
        Assert.Equal(h.ArchivedSite.Id, legacyPage.Sites[0].Id);

        // Restore archived site -> appears in Active list
        var reloadedArchived = await db.BranchSites.AsNoTracking().SingleAsync(s => s.Id == h.ArchivedSite.Id);
        var restorePage = BuildPage(db, h);
        restorePage.View = "archived";
        Assert.IsType<RedirectToPageResult>(await restorePage.OnPostToggleStatusAsync("hr-manager", reloadedArchived.Id, Convert.ToBase64String(reloadedArchived.RowVersion), default));
        Assert.Contains("restored", restorePage.SuccessMessage, StringComparison.OrdinalIgnoreCase);

        var afterRestore = BuildPage(db, h);
        await afterRestore.OnGetAsync("hr-manager", null, null, default);
        Assert.Equal(2, afterRestore.ActiveSites);
        Assert.Equal(0, afterRestore.InactiveSites);
        Assert.Contains(afterRestore.Sites, s => s.Id == h.ArchivedSite.Id);

        // Archive it again -> removed from main Active list
        var restoredRow = await db.BranchSites.AsNoTracking().SingleAsync(s => s.Id == h.ArchivedSite.Id);
        var archivePage = BuildPage(db, h);
        Assert.IsType<RedirectToPageResult>(await archivePage.OnPostToggleStatusAsync("hr-manager", restoredRow.Id, Convert.ToBase64String(restoredRow.RowVersion), default));
        Assert.Contains("archived", archivePage.SuccessMessage, StringComparison.OrdinalIgnoreCase);

        var afterArchive = BuildPage(db, h);
        await afterArchive.OnGetAsync("hr-manager", null, null, default);
        Assert.Equal(1, afterArchive.ActiveSites);
        Assert.Equal(1, afterArchive.InactiveSites);
        Assert.DoesNotContain(afterArchive.Sites, s => s.Id == h.ArchivedSite.Id);
    }

    [Fact]
    public async Task Occupied_branch_cannot_be_archived()
    {
        await using var db = fixture.NewContext();
        var h = await SeedAsync(db);
        var now = DateTimeOffset.UtcNow;
        var code = Guid.NewGuid().ToString("N")[..8];

        var grade = new JobGrade { GradeCode = code, GradeName = "Grade", GradeLevel = 1, IsActive = true, CreatedAt = now };
        var dept = new Department { CompanyId = h.Company.Id, BranchId = h.ActiveSite.Id, DepartmentCode = code, DepartmentName = "Dept", IsActive = true, CreatedAt = now };
        db.AddRange(grade, dept);
        await db.SaveChangesAsync();
        var pos = new Position { CompanyId = h.Company.Id, DepartmentId = dept.Id, JobGradeId = grade.Id, PositionCode = code, PositionTitle = "Pos", IsActive = true, CreatedAt = now };
        db.Add(pos);
        await db.SaveChangesAsync();
        db.Add(new Employee { CompanyId = h.Company.Id, BranchId = h.ActiveSite.Id, DepartmentId = dept.Id, PositionId = pos.Id, JobGradeId = grade.Id, FullName = "Assigned Staff", IsActive = true, CreatedAt = now });
        await db.SaveChangesAsync();

        var fresh = await db.BranchSites.AsNoTracking().SingleAsync(s => s.Id == h.ActiveSite.Id);
        var page = BuildPage(db, h);
        Assert.IsType<RedirectToPageResult>(await page.OnPostToggleStatusAsync("hr-manager", fresh.Id, Convert.ToBase64String(fresh.RowVersion), default));
        Assert.Contains("active employee", page.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(await db.BranchSites.Where(s => s.Id == h.ActiveSite.Id).Select(s => s.IsActive).SingleAsync());
    }
}
