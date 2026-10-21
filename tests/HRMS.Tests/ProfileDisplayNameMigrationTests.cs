using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;
namespace HRMS.Tests;
public sealed class ProfileDisplayNameMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Additive_nullable_column_is_approved_idempotent_and_never_backfills_names()
    {
        await using var db = fixture.NewContext(); var id = await fixture.AddUserAsync("display-name-migration@example.invalid");
        var user = await db.Users.AsNoTracking().SingleAsync(x => x.Id == id);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.users DROP COLUMN display_name"); // Only this disposable test database.
        var root = ModuleAuditNavigationMigrationTests.Root(); var script = await File.ReadAllTextAsync(Path.Combine(root, "Database/127_ProfileDisplayName.sql"));
        await db.Database.OpenConnectionAsync();
        Assert.Equal(55820, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(script))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveProfileDisplayName',@value=1;");
        await db.Database.ExecuteSqlRawAsync(script); await db.Database.ExecuteSqlRawAsync(script);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root, "Database/128_VerifyProfileDisplayName.sql")));
        var after = await db.Users.AsNoTracking().SingleAsync(x => x.Id == id); Assert.Null(after.DisplayName); Assert.Equal(user.Email, after.Email); Assert.Equal(user.PasswordHash, after.PasswordHash); Assert.Equal(user.UpdatedAt, after.UpdatedAt);
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }
}
