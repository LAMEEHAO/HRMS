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
    IOptions<AuthenticationOptions> options) : IAuthenticationService
{
    public async Task<AuthenticationResult> AuthenticateAsync(
        string email,
        string password,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var normalizedEmail = email.Trim();
        var now = DateTimeOffset.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var user = await db.Users
            .Include(x => x.UserRoles)
                .ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => x.Email == normalizedEmail, cancellationToken);

        // All account-state failures deliberately return the same result so callers
        // cannot use the login endpoint to enumerate users or account status.
        if (user is null || user.DeletedAt is not null || !user.IsActive || user.LockedAt is not null)
        {
            return new AuthenticationResult(false);
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            user.FailedLoginAttempts++;
            user.UpdatedAt = now;
            if (user.FailedLoginAttempts >= Math.Max(1, options.Value.MaximumFailedAttempts))
            {
                user.LockedAt = now;
            }

            await db.SaveChangesAsync(cancellationToken);
            return new AuthenticationResult(false);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, password);
            user.PasswordChangedAt = now;
        }

        user.FailedLoginAttempts = 0;
        user.LastLoginAt = now;
        user.LastLoginIp = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress[..Math.Min(ipAddress.Length, 45)];
        user.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);

        var role = user.UserRoles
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
