using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using HrmsLogin.Services.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HRMS.Tests;

internal static class TestLocalization
{
    public static void AddTestLocalization(this IServiceCollection services)
    {
        services.AddLocalization();
        services.AddSingleton(new TranslationCatalog(
            Path.Combine(ModuleAuditNavigationMigrationTests.Root(), "Resources", "i18n")));
    }
}

/// <summary>Records every message instead of sending it. No SMTP is ever contacted.</summary>
public sealed class RecordingEmailSender : IHrmsEmailSender
{
    public List<(string Email, string Url)> Resets { get; } = [];
    public List<EmailMessage> Messages { get; } = [];

    public Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken)
    {
        Resets.Add((email, resetUrl));
        return Task.CompletedTask;
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// A throw-away SQL Server database built from the EF model (so it matches the real schema),
/// created once per test class and dropped afterwards. Defaults to LocalDB; set
/// HRMS_TEST_SQL_SERVER to a connection string (without a Database) to use another server.
/// Foreign keys are switched off so a test only needs the rows it cares about.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private static readonly SemaphoreSlim ManifestLock = new(1,1);
    private readonly string _server = (Environment.GetEnvironmentVariable("HRMS_TEST_SQL_SERVER")
        ?? "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=True").TrimEnd(';');

    private string ConnectionString => $"{_server};Database=HRMS_Tests_{Id}";
    private string Id { get; } = Guid.NewGuid().ToString("N");

    // Same options as the app (Program.cs): the retrying execution strategy is what rejects a bare
    // BeginTransaction, so tests must use it or they would not catch that mistake.
    public HrmsDbContext NewContext(bool notifications = false) => new(new DbContextOptionsBuilder<HrmsDbContext>()
        .UseSqlServer(ConnectionString, sql => sql.EnableRetryOnFailure(3)).Options,
        notifications ? Microsoft.Extensions.Options.Options.Create(new HrmsLogin.Options.NotificationOptions()) : null);

    public HrmsDbContext NewScopedContext(long? companyId = null, Microsoft.AspNetCore.Http.IHttpContextAccessor? http = null) =>
        new(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(ConnectionString, sql => sql.EnableRetryOnFailure(3)).Options,
            companyAuthorization: Microsoft.Extensions.Options.Options.Create(new HrmsLogin.Options.CompanyAuthorizationOptions { Enabled = true }),
            httpContextAccessor: http) { AuthorizationCompanyId = companyId };

    public async Task InitializeAsync()
    {
        await using (var master = new SqlConnection(_server + ";Database=master"))
        {
            await master.OpenAsync();
            await using var create = master.CreateCommand();
            create.CommandText = $"CREATE DATABASE [HRMS_Tests_{Id}]";
            await create.ExecuteNonQueryAsync();
        }

        // Optional ownership manifest allows a test runner to clean its own database after a host crash.
        if (Environment.GetEnvironmentVariable("HRMS_TEST_DATABASE_MANIFEST") is { Length: >0 } manifest)
        {
            await ManifestLock.WaitAsync();
            try { await File.AppendAllTextAsync(manifest, $"HRMS_Tests_{Id}\n"); }
            finally { ManifestLock.Release(); }
        }
        await using var db = NewContext();
        // Many columns default to NEXT VALUE FOR a sequence that the real database creates from
        // its SQL scripts but the EF model does not declare. Create those first so the model's
        // tables can be built.
        var declared = db.Model.GetSequences().Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = Regex.Matches(db.Database.GenerateCreateScript(), @"NEXT VALUE FOR \[dbo\]\.\[(?<name>\w+)\]")
            .Select(m => m.Groups["name"].Value).Where(name => !declared.Contains(name)).Distinct();
#pragma warning disable EF1002 // names come from the regex \w+ over the app's own model, in a throw-away test database
        foreach (var name in missing)
            await db.Database.ExecuteSqlRawAsync($"CREATE SEQUENCE [dbo].[{name}] AS bigint START WITH 1 INCREMENT BY 1");
#pragma warning restore EF1002
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync(
            """
            -- The live leave procedures still read this SQL-only setting.
            IF COL_LENGTH('dbo.LeaveTypes', 'EntitlementBasis') IS NULL
                ALTER TABLE dbo.LeaveTypes ADD EntitlementBasis nvarchar(30) NOT NULL DEFAULT(N'Annual');

            DECLARE @sql nvarchar(max) = N'';
            SELECT @sql += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N' NOCHECK CONSTRAINT ALL;' FROM sys.tables;
            EXEC sp_executesql @sql;
            """);
    }

    public async Task DisposeAsync()
    {
        await using (var db = NewContext()) await db.Database.EnsureDeletedAsync();
        SqlConnection.ClearAllPools();
    }

    public static readonly PasswordHasher<UserAccount> Hasher = new();

    public async Task<long> AddUserAsync(string email, string password = "Old-Passw0rd!x", bool active = true,
        bool deleted = false, DateTimeOffset? lockedAt = null, int failedAttempts = 0, DateTimeOffset? passwordChangedAt = null)
    {
        await using var db = NewContext();
        var now = DateTimeOffset.UtcNow;
        var user = new UserAccount
        {
            Email = email, IsActive = active, DeletedAt = deleted ? now : null, LockedAt = lockedAt,
            FailedLoginAttempts = failedAttempts, MustChangePassword = true, PasswordChangedAt = passwordChangedAt,
            CreatedAt = now, UpdatedAt = now
        };
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    public async Task<UserAccount> GetUserAsync(long id)
    {
        await using var db = NewContext();
        return await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
    }
}
