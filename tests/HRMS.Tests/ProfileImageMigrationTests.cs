using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class ProfileImageMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Manual_migration_is_gated_idempotent_and_preserves_existing_data_with_trusted_constraints()
    {
        await using var db = fixture.NewContext();
        // Only this disposable fixture's empty image table, never the configured HRMS database.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.profile_images");
        var users = await db.Users.CountAsync(); var employees = await db.Employees.CountAsync(); var audits = await db.AuditLogs.CountAsync(); var grants = await db.RoleModulePermissions.CountAsync();
        var root = ModuleAuditNavigationMigrationTests.Root(); var migration = await File.ReadAllTextAsync(Path.Combine(root, "Database/125_ProfileImages.sql"));
        await db.Database.OpenConnectionAsync();
        Assert.Equal(55800, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(migration))).Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'ApproveProfileImages',@value=1;");
        await db.Database.ExecuteSqlRawAsync(migration); await db.Database.ExecuteSqlRawAsync(migration);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root, "Database/126_VerifyProfileImages.sql")));
        Assert.Equal(users, await db.Users.CountAsync()); Assert.Equal(employees, await db.Employees.CountAsync()); Assert.Equal(audits, await db.AuditLogs.CountAsync()); Assert.Equal(grants, await db.RoleModulePermissions.CountAsync());
        Assert.Empty(await db.Set<ProfileImage>().ToListAsync());
        // Actual SQL migration constraints reject orphaned actors/owners (EnsureCreated fixtures normally disable FKs).
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("INSERT dbo.profile_images VALUES(NEWID(),999999,999999,N'EMPLOYEE',0x01,512,512,SYSDATETIMEOFFSET(),999999)"));
    }
}
