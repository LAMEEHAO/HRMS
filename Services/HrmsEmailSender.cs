namespace HrmsLogin.Services;

public sealed record EmailAttachment(string Name, string ContentType, byte[] Content);
public sealed record EmailInlineImage(string ContentId, string FileName, string ContentType, byte[] Content, Guid Id = default);
public sealed record EmailMessage(string To, string Subject, string Text, string? Html = null, IReadOnlyList<EmailAttachment>? Attachments = null, IReadOnlyList<EmailInlineImage>? InlineImages = null, long? CompanyId = null);

public interface IHrmsEmailSender
{
    Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken);
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken) => throw new InvalidOperationException("Email delivery is not configured.");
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
