using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public interface IAuthenticationService
{
    Task<AuthenticationResult> AuthenticateAsync(string email, string password, string? ipAddress, CancellationToken cancellationToken);
}

public sealed record AuthenticationResult(
    bool Succeeded,
    UserAccount? User = null,
    string RoleCode = "UNASSIGNED",
    string RoleName = "Unassigned");

public sealed class AuthenticationService(
    HrmsDbContext db,
    IPasswordHasher<UserAccount> passwordHasher,
    IOptions<AuthenticationOptions> options,
    ICompanyTimeService? companyTime = null) : IAuthenticationService
{
    private static readonly UserAccount DummyUser = new();
    private static readonly string DummyHash = new PasswordHasher<UserAccount>()
        .HashPassword(DummyUser, Guid.NewGuid().ToString("N"));

    public async Task<AuthenticationResult> AuthenticateAsync(
        string email,
        string password,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email.Trim();
        var now = DateTimeOffset.UtcNow;

        var user = await db.Users.AsNoTracking()
            .Include(x => x.UserRoles)
                .ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.Email == normalizedEmail, cancellationToken);

        // All account-state failures deliberately return the same result so callers
        // cannot use the login endpoint to enumerate users or account status.
        if (user is null || user.DeletedAt is not null || !user.IsActive || user.LockedAt is not null
            || user.LoginFailureLockedUntil > now)
        {
            passwordHasher.VerifyHashedPassword(DummyUser, DummyHash, password);
            return new AuthenticationResult(false);
        }

        var eligibleAccount = db.Users.Where(value => value.Id == user.Id && value.IsActive
            && value.DeletedAt == null && value.LockedAt == null && value.PasswordHash == user.PasswordHash
            && (value.LoginFailureLockedUntil == null || value.LoginFailureLockedUntil <= now));
        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            var maximum = Math.Max(1, options.Value.MaximumFailedAttempts);
            var lockedUntil = now.AddMinutes(AuthenticationOptions.FailureLockMinutes);
            await eligibleAccount
                .ExecuteUpdateAsync(update => update
                    .SetProperty(value => value.FailedLoginAttempts,
                        value => value.LoginFailureLockedUntil == null ? value.FailedLoginAttempts + 1 : 1)
                    .SetProperty(value => value.LoginFailureLockedUntil,
                        value => (value.LoginFailureLockedUntil == null ? value.FailedLoginAttempts + 1 : 1) >= maximum
                            ? lockedUntil : (DateTimeOffset?)null)
                    .SetProperty(value => value.UpdatedAt, now), cancellationToken);
            return new AuthenticationResult(false);
        }

        var passwordHash = verification == PasswordVerificationResult.SuccessRehashNeeded
            ? passwordHasher.HashPassword(user, password) : user.PasswordHash;
        var loginIp = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress[..Math.Min(ipAddress.Length, 45)];
        var updated = await eligibleAccount.ExecuteUpdateAsync(update => update
            .SetProperty(value => value.PasswordHash, passwordHash)
            .SetProperty(value => value.FailedLoginAttempts, 0)
            .SetProperty(value => value.LoginFailureLockedUntil, (DateTimeOffset?)null)
            .SetProperty(value => value.LastLoginAt, now)
            .SetProperty(value => value.LastLoginIp, loginIp)
            .SetProperty(value => value.UpdatedAt, now), cancellationToken);
        if (updated != 1)
            return new AuthenticationResult(false);

        user.PasswordHash = passwordHash;
        user.FailedLoginAttempts = 0;
        user.LoginFailureLockedUntil = null;
        user.LastLoginAt = now;
        user.LastLoginIp = loginIp;
        user.UpdatedAt = now;

        var homeCompanyId = user.EmployeeId.HasValue
            ? await db.Employees.AsNoTracking().Where(value => value.Id == user.EmployeeId.Value && value.DeletedAt == null)
                .Select(value => (long?)value.CompanyId).SingleOrDefaultAsync(cancellationToken)
            : null;
        var today = companyTime is null ? DateOnly.FromDateTime(DateTime.UtcNow)
            : await companyTime.GetTodayForCompanyAsync(homeCompanyId, cancellationToken);
        var assignments = db.CompanyAuthorizationEnabled
            ? await db.UserRoles.IgnoreQueryFilters().Include(x => x.Role)
                .Where(x => x.UserId == user.Id && x.CompanyId == homeCompanyId).ToListAsync(cancellationToken)
            : user.UserRoles.ToList();
        var role = assignments
            .Where(x => x.ValidFrom <= today
                && (x.ValidUntil is null || x.ValidUntil >= today)
                && x.Role.IsActive
                && x.Role.DeletedAt is null)
            .OrderByDescending(x => x.IsPrimary)
            .ThenBy(x => x.Role.RoleName)
            .Select(x => x.Role)
            .FirstOrDefault();

        return new AuthenticationResult(
            true,
            user,
            role?.RoleCode ?? "UNASSIGNED",
            role?.RoleName ?? "Unassigned");
    }
}
