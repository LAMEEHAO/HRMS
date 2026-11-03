using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class ModuleAuditNavigationMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    internal static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "HRMS.Login.csproj"))) root = root.Parent;
        return root?.FullName ?? throw new InvalidOperationException("Repository root missing.");
    }

    [Fact]
    public async Task Navigation_migration_is_explicitly_gated_idempotent_preserves_grants_and_rolls_back_collisions()
    {
        await using var db = fixture.NewContext();
        foreach (var item in AuditTrailCatalog.All.Where(m => m.Code != "APPRAISAL_AUDIT_TRAIL"))
        {
            var parent = new Module { ModuleCode = item.ParentCode, ModuleName = item.Title, ModuleType = "GROUP", IsActive = true };
            db.Add(parent); await db.SaveChangesAsync();
            if (item.Reused) db.Add(new Module { ModuleCode = item.Code, ModuleName = "Original audit label", RouteSlug = item.Slug, ParentModuleId = parent.Id,
                ModuleType = "PAGE", IsActive = true, SupportsExport = true, IsSensitive = false });
        }
        await db.SaveChangesAsync();
        var reused = await db.Modules.Where(m => m.RouteSlug == "payroll-audit" || m.RouteSlug == "leave-setup-audit").ToListAsync();
        foreach (var module in reused) db.Add(new RoleModulePermission { ModuleId = module.Id, RoleId = 999, CompanyId = 777, CanView = true, CanViewSensitive = false });
        await db.SaveChangesAsync();
        var grantBefore = System.Text.Json.JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync());
        var sql = await File.ReadAllTextAsync(Path.Combine(Root(), "Database/119_ModuleAuditTrailNavigation.sql"));
        // Keep one connection so SESSION_CONTEXT applies; this database is owned by the disposable fixture.
        await db.Database.OpenConnectionAsync();
        var denied = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql)); Assert.Equal(55500, denied.Number);
        Assert.Equal(9, await db.Modules.CountAsync());
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveModuleAuditTrailNavigation',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql); var afterFirst = await db.Modules.AsNoTracking().OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(14, afterFirst.Count);
        await db.Database.ExecuteSqlRawAsync(sql);
        Assert.Equal(14, await db.Modules.CountAsync());
        Assert.Equal(grantBefore, System.Text.Json.JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync()));
        foreach (var item in AuditTrailCatalog.All.Where(m => m.Code != "APPRAISAL_AUDIT_TRAIL"))
        {
            var m = await db.Modules.AsNoTracking().SingleAsync(m => m.ModuleCode == item.Code);
            Assert.Equal("Audit Trail", m.ModuleName); Assert.Equal(item.Slug, m.RouteSlug); Assert.True(m.IsSensitive);
            Assert.False(m.SupportsCreate || m.SupportsEdit || m.SupportsDelete || m.SupportsApprove || m.SupportsExport);
            if (item.Reused) Assert.Equal(reused.Single(r => r.ModuleCode == item.Code).Id, m.Id);
            else Assert.False(await db.RoleModulePermissions.AnyAsync(p => p.ModuleId == m.Id));
        }
        Assert.False(await db.Modules.AnyAsync(m => m.RouteSlug == "appraisal-audit-trail" || m.RouteSlug == "learning-audit-trail"));
        await using (var verification = db.Database.GetDbConnection().CreateCommand())
        {
            verification.CommandText = await File.ReadAllTextAsync(Path.Combine(Root(), "Database/120_VerifyModuleAuditTrailNavigation.sql"));
            await using var rows = await verification.ExecuteReaderAsync(); var checkedRows = 0;
            while (await rows.ReadAsync()) { Assert.Equal("PASS", rows.GetString(rows.GetOrdinal("verification"))); checkedRows++; }
            Assert.Equal(7, checkedRows);
        }
        var collision = await db.Modules.SingleAsync(m => m.ModuleCode == "ASSET_AUDIT_TRAIL"); collision.DeletedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var failed = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql)); Assert.Equal(55503, failed.Number);
        Assert.Equal(grantBefore, System.Text.Json.JsonSerializer.Serialize(await db.RoleModulePermissions.AsNoTracking().OrderBy(p => p.Id).ToListAsync()));
        Assert.Equal(0, await db.AuditLogs.CountAsync());
    }
}
