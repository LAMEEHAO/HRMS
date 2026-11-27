using System.Security.Claims;
using System.Text.Json;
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

public sealed class JobGradeReorderArchiveTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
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
        long ActorId,
        RequestAccessor Http,
        CurrentCompanyContext Current,
        NotificationTests.TestNavigation Nav,
        HrSetupWriteService Writer,
        List<JobGrade> Grades);

    private async Task<Harness> SeedAsync(HrmsDbContext db, int activeCount = 3, int archivedCount = 1)
    {
        var prefix = "JG" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
        var now = DateTimeOffset.UtcNow;

        var company = new Company
        {
            CompanyCode = prefix,
            CompanyName = $"Job Grade Test Co {prefix}",
            IsActive = true,
            CreatedAt = now
        };
        db.Add(company);
        await db.SaveChangesAsync();

        var grades = new List<JobGrade>();
        var total = activeCount + archivedCount;
        for (var i = 1; i <= total; i++)
        {
            var g = new JobGrade
            {
                GradeCode = $"{prefix}-{i}",
                GradeName = $"Grade {i}",
                GradeLevel = i,
                IsActive = true,
                CreatedAt = now
            };
            db.Add(g);
            grades.Add(g);
        }
        await db.SaveChangesAsync();

        for (var i = 0; i < total; i++)
        {
            db.Add(new CompanyJobGrade
            {
                CompanyId = company.Id,
                JobGradeId = grades[i].Id,
                MinimumSalary = 2000 + i * 500,
                MaximumSalary = 3000 + i * 500,
                IsActive = i < activeCount,
                CreatedAt = now
            });
        }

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
        return new Harness(company, actor, http, current, nav, writer, grades);
    }

    private static JobGradeModel BuildPage(HrmsDbContext db, Harness h)
    {
        var catalog = new RoleDashboardCatalog();
        var page = new JobGradeModel(
            db,
            catalog,
            new RoleDashboardResolver(catalog),
            h.Nav,
            new JobGradeSchemaService(db),
            new SystemParameterService(db, h.Current),
            h.Writer)
        {
            PageContext = new PageContext { HttpContext = h.Http.HttpContext! },
            TempData = new TempDataDictionary(h.Http.HttpContext!, new MemoryTempData())
        };
        return page;
    }

    private static string Token(byte[] rowVersion) => Convert.ToBase64String(rowVersion);

    [Fact]
    public async Task Active_list_hides_deactivated_grades_and_archived_view_shows_and_restores_them()
    {
        await using var db = fixture.NewContext();
        var h = await SeedAsync(db, activeCount: 3, archivedCount: 1);

        // Default view shows only Active grades (excludes the 1 deactivated grade)
        var mainPage = BuildPage(db, h);
        Assert.IsType<PageResult>(await mainPage.OnGetAsync("hr-manager", null, null, default));
        Assert.False(mainPage.IsArchivedView);
        Assert.Equal(4, mainPage.TotalJobGrades);
        Assert.Equal(3, mainPage.ActiveJobGrades);
        Assert.Equal(1, mainPage.InactiveJobGrades);
        Assert.Equal(3, mainPage.JobGrades.Count);
        Assert.DoesNotContain(mainPage.JobGrades, g => g.Id == h.Grades[3].Id);
        Assert.True(mainPage.CanReorder);

        // Archived view shows only the deactivated grade and disables drag reorder
        var archivedPage = BuildPage(db, h);
        archivedPage.View = "archived";
        Assert.IsType<PageResult>(await archivedPage.OnGetAsync("hr-manager", null, null, default));
        Assert.True(archivedPage.IsArchivedView);
        Assert.Single(archivedPage.JobGrades);
        Assert.Equal(h.Grades[3].Id, archivedPage.JobGrades[0].Id);
        Assert.False(archivedPage.CanReorder);

        // Archive an active grade -> leaves Active list, appears in Archived list
        var target = await db.JobGrades.AsNoTracking().SingleAsync(g => g.Id == h.Grades[1].Id);
        var archivePage = BuildPage(db, h);
        Assert.IsType<RedirectToPageResult>(await archivePage.OnPostToggleStatusAsync("hr-manager", target.Id, Token(target.RowVersion), default));
        Assert.Contains("archived", archivePage.SuccessMessage, StringComparison.OrdinalIgnoreCase);

        var afterArchiveMain = BuildPage(db, h);
        await afterArchiveMain.OnGetAsync("hr-manager", null, null, default);
        Assert.Equal(2, afterArchiveMain.ActiveJobGrades);
        Assert.Equal(2, afterArchiveMain.InactiveJobGrades);
        Assert.DoesNotContain(afterArchiveMain.JobGrades, g => g.Id == target.Id);

        // Restore the archived grade -> returns to Active list
        var archivedReloaded = await db.JobGrades.AsNoTracking().SingleAsync(g => g.Id == target.Id);
        var restorePage = BuildPage(db, h);
        restorePage.View = "archived";
        Assert.IsType<RedirectToPageResult>(await restorePage.OnPostToggleStatusAsync("hr-manager", archivedReloaded.Id, Token(archivedReloaded.RowVersion), default));
        Assert.Contains("restored", restorePage.SuccessMessage, StringComparison.OrdinalIgnoreCase);

        var afterRestoreMain = BuildPage(db, h);
        await afterRestoreMain.OnGetAsync("hr-manager", null, null, default);
        Assert.Equal(3, afterRestoreMain.ActiveJobGrades);
        Assert.Contains(afterRestoreMain.JobGrades, g => g.Id == target.Id);
    }

    [Fact]
    public async Task Reorder_updates_grade_levels_atomically_audits_only_changed_rows_and_returns_fresh_row_versions()
    {
        await using var db = fixture.NewContext();
        var h = await SeedAsync(db, activeCount: 4, archivedCount: 1);
        var auditBefore = await db.AuditLogs.CountAsync(a => a.CompanyId == h.Company.Id && a.EntityType == "JobGrade");

        // Initial order: [0]=lvl1, [1]=lvl2, [2]=lvl3, [3]=lvl4
        // Drag [2] (lvl3) to position 1 -> new order: [0](unchanged=1), [2](new=2), [1](new=3), [3](unchanged=4)
        var loaded = await db.JobGrades.AsNoTracking()
            .Where(g => h.Grades.Take(4).Select(x => x.Id).Contains(g.Id))
            .OrderBy(g => g.GradeLevel)
            .ToListAsync();

        var page = BuildPage(db, h);
        var request = new JobGradeModel.ReorderJobGradesRequest
        {
            Items =
            [
                new() { Id = loaded[0].Id, RowVersion = Token(loaded[0].RowVersion) },
                new() { Id = loaded[2].Id, RowVersion = Token(loaded[2].RowVersion) },
                new() { Id = loaded[1].Id, RowVersion = Token(loaded[1].RowVersion) },
                new() { Id = loaded[3].Id, RowVersion = Token(loaded[3].RowVersion) }
            ]
        };

        var result = Assert.IsType<JsonResult>(await page.OnPostReorderAsync("hr-manager", request, default));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(2, doc.RootElement.GetProperty("changed").GetInt32());

        // Verify persisted GradeLevels
        var persisted = await db.JobGrades.AsNoTracking()
            .Where(g => h.Grades.Take(4).Select(x => x.Id).Contains(g.Id))
            .ToDictionaryAsync(g => g.Id);
        Assert.Equal(1, persisted[loaded[0].Id].GradeLevel);
        Assert.Equal(2, persisted[loaded[2].Id].GradeLevel);
        Assert.Equal(3, persisted[loaded[1].Id].GradeLevel);
        Assert.Equal(4, persisted[loaded[3].Id].GradeLevel);

        // Verify ONLY the 2 changed grades generated audit events (untouched rows did not)
        var auditAfter = await db.AuditLogs.AsNoTracking()
            .Where(a => a.CompanyId == h.Company.Id && a.EntityType == "JobGrade")
            .ToListAsync();
        Assert.Equal(auditBefore + 2, auditAfter.Count);
        Assert.Contains(auditAfter, a => a.EntityId == loaded[2].Id && a.MetadataJson!.Contains("GradeLevel"));
        Assert.Contains(auditAfter, a => a.EntityId == loaded[1].Id && a.MetadataJson!.Contains("GradeLevel"));

        // Verify returned RowVersions allow an immediate second consecutive reorder without page reload
        var returnedGrades = doc.RootElement.GetProperty("grades").EnumerateArray()
            .ToDictionary(el => el.GetProperty("id").GetInt64(), el => el.GetProperty("rowVersion").GetString()!);

        var secondRequest = new JobGradeModel.ReorderJobGradesRequest
        {
            Items =
            [
                new() { Id = loaded[3].Id, RowVersion = returnedGrades[loaded[3].Id] },
                new() { Id = loaded[0].Id, RowVersion = returnedGrades[loaded[0].Id] },
                new() { Id = loaded[2].Id, RowVersion = returnedGrades[loaded[2].Id] },
                new() { Id = loaded[1].Id, RowVersion = returnedGrades[loaded[1].Id] }
            ]
        };
        var secondPage = BuildPage(db, h);
        var secondResult = Assert.IsType<JsonResult>(await secondPage.OnPostReorderAsync("hr-manager", secondRequest, default));
        using var doc2 = JsonDocument.Parse(JsonSerializer.Serialize(secondResult.Value));
        Assert.True(doc2.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(4, doc2.RootElement.GetProperty("changed").GetInt32());
        Assert.Equal(1, await db.JobGrades.AsNoTracking().Where(g => g.Id == loaded[3].Id).Select(g => g.GradeLevel).SingleAsync());
    }

    [Fact]
    public async Task Reorder_rejects_unauthorized_stale_archived_and_duplicate_requests_without_changes()
    {
        await using var db = fixture.NewContext();
        var h = await SeedAsync(db, activeCount: 3, archivedCount: 1);
        var loaded = await db.JobGrades.AsNoTracking()
            .Where(g => h.Grades.Select(x => x.Id).Contains(g.Id))
            .OrderBy(g => g.GradeLevel)
            .ToListAsync();

        // 1. View-only user -> Forbid
        h.Nav.Edit = false;
        var forbidPage = BuildPage(db, h);
        var forbidRes = await forbidPage.OnPostReorderAsync("hr-manager", new JobGradeModel.ReorderJobGradesRequest
        {
            Items =
            [
                new() { Id = loaded[1].Id, RowVersion = Token(loaded[1].RowVersion) },
                new() { Id = loaded[0].Id, RowVersion = Token(loaded[0].RowVersion) }
            ]
        }, default);
        Assert.IsType<ForbidResult>(forbidRes);
        h.Nav.Edit = true;

        // 2. Archived grade included in reorder payload -> Conflict
        var archivedConflict = await BuildPage(db, h).OnPostReorderAsync("hr-manager", new JobGradeModel.ReorderJobGradesRequest
        {
            Items =
            [
                new() { Id = loaded[3].Id, RowVersion = Token(loaded[3].RowVersion) },
                new() { Id = loaded[0].Id, RowVersion = Token(loaded[0].RowVersion) }
            ]
        }, default);
        Assert.IsType<ConflictObjectResult>(archivedConflict);

        // 3. Stale RowVersion -> Conflict
        var staleConflict = await BuildPage(db, h).OnPostReorderAsync("hr-manager", new JobGradeModel.ReorderJobGradesRequest
        {
            Items =
            [
                new() { Id = loaded[1].Id, RowVersion = Token(new byte[8]) },
                new() { Id = loaded[0].Id, RowVersion = Token(loaded[0].RowVersion) }
            ]
        }, default);
        Assert.IsType<ConflictObjectResult>(staleConflict);

        // 4. Duplicate IDs -> BadRequest
        var dupBad = await BuildPage(db, h).OnPostReorderAsync("hr-manager", new JobGradeModel.ReorderJobGradesRequest
        {
            Items =
            [
                new() { Id = loaded[0].Id, RowVersion = Token(loaded[0].RowVersion) },
                new() { Id = loaded[0].Id, RowVersion = Token(loaded[0].RowVersion) }
            ]
        }, default);
        Assert.IsType<BadRequestObjectResult>(dupBad);

        // Original levels remained completely unchanged
        Assert.Equal(1, await db.JobGrades.AsNoTracking().Where(g => g.Id == loaded[0].Id).Select(g => g.GradeLevel).SingleAsync());
        Assert.Equal(2, await db.JobGrades.AsNoTracking().Where(g => g.Id == loaded[1].Id).Select(g => g.GradeLevel).SingleAsync());
    }
}
