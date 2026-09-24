namespace HrmsLogin.Services;

public interface IHrmsEmailSender
{
    Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken);
}

// Replace this registration with an SMTP, SendGrid, Microsoft Graph, or other
// provider implementation. The reset URL is intentionally not logged because it
// contains a bearer token.
public sealed class NotConfiguredEmailSender(ILogger<NotConfiguredEmailSender> logger) : IHrmsEmailSender
{
    public Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "Password reset requested for {Email}, but no email provider is configured. Register an IHrmsEmailSender implementation to deliver the reset link.",
            email);
        return Task.CompletedTask;
    }
}
