using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public sealed record PasswordChangeResult(bool Succeeded, string? Error = null, bool AccountLocked = false)
{
    public static readonly PasswordChangeResult Ok = new(true);
    public static PasswordChangeResult Fail(string error, bool locked = false) => new(false, error, locked);
}

/// <summary>
/// The signed-in user's own password change (used for the forced change at first
/// sign-in). The current password is verified with the same hasher as sign-in and
/// wrong attempts count toward the normal lockout. The new password must meet
/// <see cref="PasswordPolicy"/> and differ from the current password and from the
/// onboarding default. Passwords and hashes are never logged or audited.
/// </summary>
public sealed class PasswordChangeService(
    HrmsDbContext db,
    IPasswordHasher<UserAccount> passwordHasher,
    IOnboardingPasswordProvider onboardingPassword,
    IHrmsAuditWriter audit,
    IOptions<AuthenticationOptions> authenticationOptions)
{
    public const string UnavailableMessage = "Your account is unavailable. Sign in again.";
    public const string MismatchMessage = "The new passwords do not match.";
    public const string WrongCurrentMessage = "The current password is incorrect.";
    public const string SameAsCurrentMessage = "Choose a new password that is different from your current password.";
    public const string SameAsDefaultMessage = "Choose a new password that is different from the Global default new-user password.";
    public const string LockedMessage = "Too many incorrect attempts. Your account is locked; contact an administrator.";

    public async Task<PasswordChangeResult> ChangeAsync(long userId, string? currentPassword, string? newPassword,
        string? confirmPassword, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, ct);
        if (user is null || !user.IsActive || user.LockedAt is not null) return PasswordChangeResult.Fail(UnavailableMessage, user?.LockedAt is not null);

        // Rules that reveal nothing about the stored password come first.
        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal)) return PasswordChangeResult.Fail(MismatchMessage);
        if (!PasswordPolicy.IsStrong(newPassword)) return PasswordChangeResult.Fail(PasswordPolicy.Message);

        var now = DateTimeOffset.UtcNow;
        if (string.IsNullOrEmpty(currentPassword)
            || passwordHasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
        {
            user.FailedLoginAttempts++;
            user.UpdatedAt = now;
            var locked = user.FailedLoginAttempts >= Math.Max(1, authenticationOptions.Value.MaximumFailedAttempts);
            if (locked) user.LockedAt = now;
            await db.SaveChangesAsync(ct);
            return PasswordChangeResult.Fail(locked ? LockedMessage : WrongCurrentMessage, locked);
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal)) return PasswordChangeResult.Fail(SameAsCurrentMessage);
        if (await onboardingPassword.IsDefaultAsync(newPassword, ct)) return PasswordChangeResult.Fail(SameAsDefaultMessage);

        user.PasswordHash = passwordHasher.HashPassword(user, newPassword!);
        user.MustChangePassword = false;
        user.PasswordChangedAt = now;
        user.FailedLoginAttempts = 0;
        user.LoginFailureLockedUntil = null;
        user.UpdatedAt = now;
        user.UpdatedBy = user.Id;
        audit.Record("UserAccount", AuditAction.Update, user.Id, "Password changed by the account holder.", new { userId = user.Id });
        await db.SaveChangesAsync(ct);
        return PasswordChangeResult.Ok;
    }
}
