using System.Data;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Services;

public static class RoleDemoAccountSeeder
{
    private sealed record AccountSeed(
        string Email,
        string RoleCode,
        string RoleName,
        string Description,
        bool IsSystemRole,
        bool IsCrossCompany);

    private static readonly AccountSeed[] Accounts =
    [
        new("system.developer@hrms.local", "SYSTEM_DEVELOPER", "System Developer", "Technical and system configuration authority.", true, true),
        new("super.admin@hrms.local", "SUPER_ADMIN", "Super Admin", "Full HRMS administration authority.", true, true),
        new("hr.manager@hrms.local", "HR_MANAGER", "HR Manager", "HR operational control.", true, true),
        new("manager.supervisor@hrms.local", "MANAGER_SUPERVISOR", "Manager / Supervisor", "Team and subordinate scope.", true, false),
        new("employee@hrms.local", "EMPLOYEE", "Employee", "Employee self-service scope.", true, false)
    ];

    public static Task SeedAsync(IServiceProvider services) => SeedFromServicesAsync(services, Accounts);

    public static Task SeedSystemDeveloperAsync(IServiceProvider services) =>
        SeedFromServicesAsync(services, Accounts.Take(1).ToArray());

    public static Task SeedAsync(HrmsDbContext db, IPasswordHasher<UserAccount> hasher) =>
        SeedCoreAsync(db, hasher, Accounts);

    public static Task SeedSystemDeveloperAsync(HrmsDbContext db, IPasswordHasher<UserAccount> hasher) =>
        SeedCoreAsync(db, hasher, Accounts.Take(1).ToArray());

    private static async Task SeedFromServicesAsync(
        IServiceProvider services,
        IReadOnlyCollection<AccountSeed> seeds)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<UserAccount>>();
        await SeedCoreAsync(db, hasher, seeds);
    }

    private static async Task SeedCoreAsync(
        HrmsDbContext db,
        IPasswordHasher<UserAccount> hasher,
        IReadOnlyCollection<AccountSeed> seeds)
    {
        var password = Environment.GetEnvironmentVariable("HRMS_DEMO_ACCOUNTS_PASSWORD")
            ?? Environment.GetEnvironmentVariable("HRMS_SYSTEM_DEVELOPER_PASSWORD")
            ?? throw new InvalidOperationException(
                "Set HRMS_DEMO_ACCOUNTS_PASSWORD before running the role demo account seed. " +
                "The plaintext password is never written to source or SQL.");

        // Create the three database sequences outside the seed transaction. SQL Server
        // takes schema locks while creating them; keeping those locks open for the full
        // seed can block the later NEXT VALUE calls on some local/container setups.
        Console.WriteLine("Preparing HRMS ID sequences...");
        await EnsureSequenceAsync(db, "seq_roles");
        await EnsureSequenceAsync(db, "seq_users");
        await EnsureSequenceAsync(db, "seq_user_roles");
        Console.WriteLine("ID sequences are ready. Updating role accounts...");

        var executionStrategy = db.Database.CreateExecutionStrategy();
        await executionStrategy.ExecuteAsync(async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            await using var transaction = await db.Database.BeginTransactionAsync();

            var statusId = await db.Users
                .Where(x => x.IsActive && x.DeletedAt == null && x.StatusId != null)
                .Select(x => x.StatusId)
                .FirstOrDefaultAsync();

            if (string.IsNullOrWhiteSpace(statusId))
            {
                throw new InvalidOperationException("No active status_id is available from the existing dbo.users records.");
            }

            foreach (var seed in seeds)
            {
                Console.WriteLine($"  Preparing {seed.RoleName}...");
                var role = await db.Roles.SingleOrDefaultAsync(x => x.RoleCode == seed.RoleCode);
                if (role is null)
                {
                    role = new Role
                    {
                        Id = await NextFormattedIdAsync(db, "ROL", "seq_roles"),
                        RoleCode = seed.RoleCode,
                        RoleName = seed.RoleName,
                        Description = seed.Description,
                        IsSystemRole = seed.IsSystemRole,
                        IsCrossCompany = seed.IsCrossCompany,
                        IsActive = true,
                        CreatedAt = now
                    };
                    db.Roles.Add(role);
                }
                else
                {
                    role.RoleName = seed.RoleName;
                    role.Description = seed.Description;
                    role.IsSystemRole = seed.IsSystemRole;
                    role.IsCrossCompany = seed.IsCrossCompany;
                    role.IsActive = true;
                    role.DeletedAt = null;
                    role.UpdatedAt = now;
                }

                var user = await db.Users
                    .Include(x => x.UserRoles)
                    .SingleOrDefaultAsync(x => x.Email == seed.Email);

                if (user is null)
                {
                    user = new UserAccount
                    {
                        Id = await NextFormattedIdAsync(db, "USR", "seq_users"),
                        Email = seed.Email,
                        StatusId = statusId,
                        IsActive = true,
                        FailedLoginAttempts = 0,
                        MustChangePassword = false,
                        CreatedAt = now,
                        UpdatedAt = now,
                        PasswordChangedAt = now
                    };
                    db.Users.Add(user);
                }
                else
                {
                    user.StatusId = statusId;
                    user.IsActive = true;
                    user.FailedLoginAttempts = 0;
                    user.LockedAt = null;
                    user.LockReasonId = null;
                    user.MustChangePassword = false;
                    user.PasswordChangedAt = now;
                    user.DeletedAt = null;
                    user.UpdatedAt = now;
                }

                user.PasswordHash = hasher.HashPassword(user, password);

                if (user.UserRoles.Count > 0)
                {
                    db.UserRoles.RemoveRange(user.UserRoles.ToArray());
                    user.UserRoles.Clear();
                }

                user.UserRoles.Add(new UserRole
                {
                    Id = await NextFormattedIdAsync(db, "UR", "seq_user_roles"),
                    UserId = user.Id,
                    RoleId = role.Id,
                    IsPrimary = true,
                    ValidFrom = today
                });
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            Console.WriteLine("Role account transaction committed.");
        });

        Console.WriteLine("Role demo accounts are ready:");
        foreach (var seed in seeds) Console.WriteLine($"  {seed.RoleName}: {seed.Email}");
        Console.WriteLine("New IDs follow the HRMS standard (PREFIX-1, PREFIX-2, incrementing by 1).");
        Console.WriteLine("Only ASP.NET Core PasswordHasher hashes are stored in dbo.users.password_hash.");
    }

    private static async Task EnsureSequenceAsync(HrmsDbContext db, string sequenceName)
    {
        ValidateSqlName(sequenceName);
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $"""
            IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'{sequenceName}' AND schema_id = SCHEMA_ID(N'dbo'))
                EXEC(N'CREATE SEQUENCE dbo.[{sequenceName}] AS BIGINT START WITH 1 INCREMENT BY 1;');
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> NextFormattedIdAsync(HrmsDbContext db, string prefix, string sequenceName)
    {
        ValidateSqlName(sequenceName);
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = $"SELECT NEXT VALUE FOR dbo.[{sequenceName}]";
        var value = Convert.ToInt64(await command.ExecuteScalarAsync());
        return $"{prefix}-{value}";
    }

    private static void ValidateSqlName(string value)
    {
        if (value.Length == 0 || value.Any(character => !(char.IsAsciiLetterOrDigit(character) || character == '_')))
            throw new InvalidOperationException("Invalid SQL sequence name.");
    }
}
