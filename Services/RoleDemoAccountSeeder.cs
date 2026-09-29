using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class RoleDemoAccountSeeder
{
    private sealed record AccountSeed(
        string Email,
        string RoleCode,
        string RoleName,
        string Description,
        bool IsSystemRole,
        bool IsCrossCompany,
        bool CanAccessGlobal);

    private static readonly AccountSeed[] Accounts =
    [
        new("system.developer@hrms.local", "SYSTEM_DEVELOPER", "System Developer", "Technical and system configuration authority.", true, true, true),
        new("super.admin@hrms.local", "SUPER_ADMIN", "Super Admin", "Full HRMS administration authority.", true, true, true),
        new("hr.manager@hrms.local", "HR_MANAGER", "HR Manager", "HR operational control.", true, true, false),
        new("manager.supervisor@hrms.local", "MANAGER_SUPERVISOR", "Manager / Supervisor", "Team and subordinate scope.", true, false, false),
        new("employee@hrms.local", "EMPLOYEE", "Employee", "Employee self-service scope.", true, false, false)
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

        Console.WriteLine("Updating role accounts using database-generated bigint IDs...");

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

            if (!statusId.HasValue)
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
                        RoleCode = seed.RoleCode,
                        RoleName = seed.RoleName,
                        Description = seed.Description,
                        IsSystemRole = seed.IsSystemRole,
                        IsCrossCompany = seed.IsCrossCompany,
                        CanAccessGlobal = seed.CanAccessGlobal,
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
                    role.CanAccessGlobal = seed.CanAccessGlobal;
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

                var roleAssignment = user.UserRoles
                    .SingleOrDefault(assignment => assignment.RoleId == role.Id && role.Id != 0);
                var otherAssignments = user.UserRoles
                    .Where(assignment => !ReferenceEquals(assignment, roleAssignment))
                    .ToArray();
                if (otherAssignments.Length > 0)
                {
                    db.UserRoles.RemoveRange(otherAssignments);
                }

                if (roleAssignment is null)
                {
                    roleAssignment = new UserRole
                    {
                        User = user,
                        Role = role
                    };
                    user.UserRoles.Add(roleAssignment);
                }

                roleAssignment.IsPrimary = true;
                roleAssignment.ValidFrom = today;
                roleAssignment.ValidUntil = null;
            }

            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            Console.WriteLine("Role account transaction committed.");
        });

        Console.WriteLine("Role demo accounts are ready:");
        foreach (var seed in seeds) Console.WriteLine($"  {seed.RoleName}: {seed.Email}");
        Console.WriteLine("Internal IDs are database-generated bigint values.");
        Console.WriteLine("Only ASP.NET Core PasswordHasher hashes are stored in dbo.users.password_hash.");
    }
}
