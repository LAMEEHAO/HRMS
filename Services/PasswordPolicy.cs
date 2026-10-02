using System.Text.RegularExpressions;

namespace HrmsLogin.Services;

/// <summary>
/// The HRMS password rule, shared by new code (onboarding default password, forced
/// password change). ResetPassword keeps its own identical attribute and is not changed.
/// </summary>
public static partial class PasswordPolicy
{
    public const string Pattern = @"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^A-Za-z0-9]).{12,}$";
    public const string Message = "Use at least 12 characters with uppercase, lowercase, number and symbol.";

    [GeneratedRegex(Pattern)] private static partial Regex Rule();

    public static bool IsStrong(string? password) => !string.IsNullOrEmpty(password) && Rule().IsMatch(password);
}

/// <summary>
/// Supplies the temporary password given to new employee logins. Production reads the
/// securely hashed global System Parameter; the configuration implementation remains useful
/// for tests and as a one-time migration source for existing installations.
/// </summary>
public interface IOnboardingPasswordProvider
{
    /// <summary>True when the default password is configured and meets <see cref="PasswordPolicy"/>.</summary>
    bool IsConfigured { get; }

    /// <summary>The configured default password, or null when missing or weak.</summary>
    string? DefaultPassword { get; }

    /// <summary>True when <paramref name="password"/> equals the configured default (ordinal).</summary>
    bool IsDefault(string? password);

    Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(IsConfigured);

    Task<string?> GetDefaultPasswordAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(DefaultPassword);

    Task<bool> IsDefaultAsync(string? password, CancellationToken cancellationToken = default) =>
        Task.FromResult(IsDefault(password));
}

public sealed record OnboardingPasswordStatus(
    bool IsConfigured,
    DateTimeOffset? UpdatedAt,
    string UpdatedByName,
    bool RequiresReset = false);

/// <summary>
/// Supplies the reusable one-way hash stored in the global database setting. The
/// application can copy this hash to a newly-created account without ever recovering
/// the readable password, so every app instance connected to the database behaves alike.
/// </summary>
public interface IOnboardingPasswordHashProvider
{
    Task<string?> GetPasswordHashAsync(CancellationToken cancellationToken = default);
}

/// <summary>Administrative operations for the securely hashed, global onboarding password.</summary>
public interface IManageableOnboardingPasswordProvider : IOnboardingPasswordProvider, IOnboardingPasswordHashProvider
{
    Task<OnboardingPasswordStatus> GetStatusAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(string password, long? actorUserId, CancellationToken cancellationToken = default);
}

public sealed class OnboardingPasswordProvider(IConfiguration configuration) : IOnboardingPasswordProvider
{
    public const string ConfigurationKey = "Onboarding:DefaultPassword";

    public const string NotConfiguredMessage =
        "Login accounts cannot be created: the onboarding default password is not configured or does not meet the password rule. Ask an administrator.";

    // Read on every call so a rotated secret takes effect without a restart.
    private string? Raw => configuration[ConfigurationKey];

    public bool IsConfigured => PasswordPolicy.IsStrong(Raw);

    public string? DefaultPassword => IsConfigured ? Raw : null;

    public bool IsDefault(string? password)
    {
        var raw = Raw;
        return !string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(password) && string.Equals(raw, password, StringComparison.Ordinal);
    }
}
