using System.Security.Cryptography;
using System.Text;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public interface IPasswordResetService
{
    /// <summary>
    /// Issues a single-use token for an active, non-deleted account and revokes that account's
    /// earlier unused tokens. Returns null when there is no such account. <paramref name="lifetime"/>
    /// defaults to <c>Authentication:PasswordResetTokenLifetimeMinutes</c> (never less than 5 minutes).
    /// </summary>
    Task<string?> CreateTokenAsync(string email, string? ipAddress, CancellationToken cancellationToken, TimeSpan? lifetime = null);

    /// <summary>
    /// Sets a new password when the token is valid for this email. The token is consumed with a
    /// conditional update, so parallel requests cannot both succeed.
    /// </summary>
    Task<bool> ResetPasswordAsync(string email, string token, string newPassword, CancellationToken cancellationToken);
}

public sealed class PasswordResetService(
    HrmsDbContext db,
    IPasswordHasher<UserAccount> passwordHasher,
    IOptions<AuthenticationOptions> options) : IPasswordResetService
{
    /// <summary>Lifetime of a "Forgot password" link.</summary>
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(60);

    /// <summary>Lifetime of the link that lets a new account set its first password.</summary>
    public static readonly TimeSpan SetupLifetime = TimeSpan.FromHours(48);

    private static readonly TimeSpan MinimumLifetime = TimeSpan.FromMinutes(5);

    public async Task<string?> CreateTokenAsync(
        string email, string? ipAddress, CancellationToken cancellationToken, TimeSpan? lifetime = null)
    {
        var trimmed = email.Trim();
        var userId = await db.Users.AsNoTracking()
            .Where(x => x.Email == trimmed && x.DeletedAt == null && x.IsActive)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (userId is null)
        {
            return null;
        }

        var span = lifetime ?? TimeSpan.FromMinutes(options.Value.PasswordResetTokenLifetimeMinutes);
        if (span < MinimumLifetime) span = MinimumLifetime;

        var now = DateTimeOffset.UtcNow;
        await db.PasswordResetTokens
            .Where(x => x.UserId == userId && x.UsedAt == null && x.RevokedAt == null && x.DeletedAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(x => x.RevokedAt, now)
                .SetProperty(x => x.UpdatedAt, now), cancellationToken);

        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = userId.Value,
            TokenHash = HashToken(token),
            ExpiresAt = now.Add(span),
            RequestedIpAddress = string.IsNullOrWhiteSpace(ipAddress) ? null : ipAddress[..Math.Min(ipAddress.Length, 45)],
            CreatedAt = now,
            UpdatedAt = now
        });

        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    public async Task<bool> ResetPasswordAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(token) || token.Length > 256)
        {
            return false;
        }

        var trimmedEmail = email.Trim();
        var tokenHash = HashToken(token);

        // The retrying execution strategy does not allow a bare BeginTransaction, so the
        // whole unit runs inside the strategy and is retried (or rolled back) as one piece.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var now = DateTimeOffset.UtcNow;

            var candidate = await db.PasswordResetTokens.AsNoTracking()
                .Where(x => x.TokenHash == tokenHash)
                .Select(x => new { x.Id, x.UserId, x.User.Email })
                .FirstOrDefaultAsync(cancellationToken);
            if (candidate is null || !string.Equals(candidate.Email, trimmedEmail, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Single use: only the request that moves UsedAt from NULL wins. The validity rules
            // live in this same statement, so nothing can slip in between check and use.
            var claimed = await db.PasswordResetTokens
                .Where(x => x.Id == candidate.Id && x.UsedAt == null && x.RevokedAt == null
                    && x.DeletedAt == null && x.ExpiresAt > now)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.UsedAt, now)
                    .SetProperty(x => x.UpdatedAt, now), cancellationToken);
            if (claimed != 1)
            {
                return false;
            }

            // LockedAt and LockReasonId are deliberately untouched: a reset never lifts a lock an
            // administrator (or the failed-attempt limit) imposed. The attempt counter is only
            // reset on accounts that are not locked.
            var newHash = passwordHasher.HashPassword(new UserAccount { Id = candidate.UserId, Email = candidate.Email }, newPassword);
            var updated = await db.Users
                .Where(x => x.Id == candidate.UserId && x.DeletedAt == null && x.IsActive)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.PasswordHash, newHash)
                    .SetProperty(x => x.PasswordChangedAt, now)
                    .SetProperty(x => x.MustChangePassword, false)
                    .SetProperty(x => x.FailedLoginAttempts, x => x.LockedAt == null ? 0 : x.FailedLoginAttempts)
                    .SetProperty(x => x.UpdatedAt, now), cancellationToken);
            if (updated != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }

            await db.PasswordResetTokens
                .Where(x => x.UserId == candidate.UserId && x.Id != candidate.Id
                    && x.UsedAt == null && x.RevokedAt == null && x.DeletedAt == null)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.RevokedAt, now)
                    .SetProperty(x => x.UpdatedAt, now), cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
