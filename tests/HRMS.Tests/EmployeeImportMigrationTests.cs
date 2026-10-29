using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class EmployeeImportMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Schema_upgrade_is_gated_idempotent_additive_and_non_cascading()
    {
        await using var db = fixture.NewContext();
        var root = ModuleAuditNavigationMigrationTests.Root();
        var sql = await File.ReadAllTextAsync(Path.Combine(root, "Database/141_EmployeeExcelImport.sql"));
        await db.Database.OpenConnectionAsync();
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql));
        // This is the disposable fixture database, never the HRMS connection.
        Assert.StartsWith("HRMS_Tests_", db.Database.GetDbConnection().Database);
        await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.employee_import_batches;");
        var users = await db.Users.CountAsync(); var staff = await db.Employees.CountAsync(); var audit = await db.AuditLogs.CountAsync();
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveEmployeeExcelImport',@value=1;");
        await db.Database.ExecuteSqlRawAsync(sql); await db.Database.ExecuteSqlRawAsync(sql);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root, "Database/142_VerifyEmployeeExcelImport.sql")));
        Assert.Equal(users, await db.Users.CountAsync()); Assert.Equal(staff, await db.Employees.CountAsync()); Assert.Equal(audit, await db.AuditLogs.CountAsync()); Assert.Empty(await db.Set<EmployeeImportBatch>().ToArrayAsync());
        Assert.Equal(2, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.employee_import_batches') AND delete_referential_action=0 AND is_disabled=0").SingleAsync());
    }
}
