namespace HrmsLogin.Options;

public sealed class AuthenticationOptions
{
    public const string SectionName = "Authentication";

    public int MaximumFailedAttempts { get; set; } = 5;
    public int PasswordResetTokenLifetimeMinutes { get; set; } = 60;
}
