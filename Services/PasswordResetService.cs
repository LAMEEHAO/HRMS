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
    Task<string?> CreateTokenAsync(string email, string? ipAddress, CancellationToken cancellationToken);
    Task<bool> ResetPasswordAsync(string email, string token, string newPassword, CancellationToken cancellationToken);
}

public sealed class PasswordResetService(
    HrmsDbContext db,
    IPasswordHasher<UserAccount> passwordHasher,
    IOptions<AuthenticationOptions> options) : IPasswordResetService
{
    public async Task<string?> CreateTokenAsync(string email, string? ipAddress, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email == email.Trim(), cancellationToken);
        if (user is null || user.DeletedAt is not null || !user.IsActive)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var oldTokens = await db.PasswordResetTokens
            .Where(x => x.UserId == user.Id && x.UsedAt == null && x.RevokedAt == null && x.DeletedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var oldToken in oldTokens)
        {
            oldToken.RevokedAt = now;
            oldToken.UpdatedAt = now;
        }

        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        db.PasswordResetTokens.Add(new PasswordResetToken
        {
            Id = NewPrefixedId("RESET"),
            UserId = user.Id,
            TokenHash = HashToken(token),
            ExpiresAt = now.AddMinutes(Math.Max(5, options.Value.PasswordResetTokenLifetimeMinutes)),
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
        var now = DateTimeOffset.UtcNow;
        var tokenHash = HashToken(token);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var resetToken = await db.PasswordResetTokens
            .Include(x => x.User)
            .SingleOrDefaultAsync(x => x.TokenHash == tokenHash, cancellationToken);

        if (resetToken is null
            || resetToken.DeletedAt is not null
            || resetToken.UsedAt is not null
            || resetToken.RevokedAt is not null
            || resetToken.ExpiresAt <= now
            || !string.Equals(resetToken.User.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)
            || resetToken.User.DeletedAt is not null
            || !resetToken.User.IsActive)
        {
            return false;
        }

        resetToken.User.PasswordHash = passwordHasher.HashPassword(resetToken.User, newPassword);
        resetToken.User.PasswordChangedAt = now;
        resetToken.User.MustChangePassword = false;
        resetToken.User.FailedLoginAttempts = 0;
        resetToken.User.LockedAt = null;
        resetToken.User.LockReasonId = null;
        resetToken.User.UpdatedAt = now;
        resetToken.UsedAt = now;
        resetToken.UpdatedAt = now;

        var otherTokens = await db.PasswordResetTokens
            .Where(x => x.UserId == resetToken.UserId && x.Id != resetToken.Id
                && x.UsedAt == null && x.RevokedAt == null && x.DeletedAt == null)
            .ToListAsync(cancellationToken);
        foreach (var otherToken in otherTokens)
        {
            otherToken.RevokedAt = now;
            otherToken.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string NewPrefixedId(string prefix) =>
        $"{prefix}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{RandomNumberGenerator.GetInt32(1000, 9999)}00";
}
