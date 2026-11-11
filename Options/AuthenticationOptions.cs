namespace HrmsLogin.Options;

public sealed class AuthenticationOptions
{
    public const string SectionName = "Authentication";
    public const int FailureLockMinutes = 15;

    public int MaximumFailedAttempts { get; set; } = 5;
    public int PasswordResetTokenLifetimeMinutes { get; set; } = 60;

    /// <summary>
    /// Forgot Password always takes at least this long to answer, so a request for an unknown
    /// account cannot be told apart from one that sent mail by its response time.
    /// </summary>
    public int ForgotPasswordMinimumResponseMilliseconds { get; set; } = 1500;
}
