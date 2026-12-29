using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace HrmsLogin.Services;

public sealed class SmtpHrmsEmailSender(
    IConfiguration config,
    IHostEnvironment environment,
    ILogger<SmtpHrmsEmailSender> logger,
    ICompanyEmailSettingsService? companyEmailSettings = null) : IHrmsEmailSender
{
    /// <summary>
    /// Development-only escape hatch for a mail server whose TLS certificate is expired or
    /// untrusted. Skipping the check lets anyone on the network read the mailbox password, so it
    /// is honoured only when the app runs in the Development environment; in any other
    /// environment the setting is ignored (and a warning is logged when it is set).
    /// </summary>
    public const string AcceptAnyCertificateKey = SmtpTlsCertificateValidator.AcceptAnyCertificateKey;

    /// <summary>
    /// Optional SHA-256 thumbprint pin allowing an expired certificate whose issuer chain is
    /// otherwise valid. Remove once the mail server certificate is renewed.
    /// </summary>
    public const string TrustedCertificateThumbprintKey = SmtpTlsCertificateValidator.TrustedCertificateThumbprintKey;

    /// <summary>
    /// Optional comma/semicolon-separated SMTP hostnames explicitly allowed to use the pinned
    /// certificate (restricts the pin to those hosts and permits SAN hostname mismatches for them).
    /// </summary>
    public const string TrustedCertificateHostsKey = SmtpTlsCertificateValidator.TrustedCertificateHostsKey;

    public Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken ct) =>
        SendAsync(new(email, "Reset your HRMS password", "Use this private link to set your password:\n" + resetUrl + "\nIf you did not request this, ignore this message."), ct);

    public async Task SendAsync(EmailMessage mail, CancellationToken ct)
    {
        var effective = companyEmailSettings != null
            ? await companyEmailSettings.ResolveEffectiveAsync(mail.CompanyId, preferAccountingFallback: false, ct)
            : ResolveFromConfigurationOnly();

        if (effective is null)
            throw new InvalidOperationException("SMTP sender or host is not configured. Configure outgoing email in Global Settings or Company Settings.");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(effective.FromName, effective.FromEmail));
        message.To.Add(MailboxAddress.Parse(mail.To));
        message.Subject = mail.Subject;
        if (!string.IsNullOrWhiteSpace(effective.ReplyTo))
            message.ReplyTo.Add(MailboxAddress.Parse(effective.ReplyTo));

        var body = new BodyBuilder
        {
            TextBody = mail.Text,
            HtmlBody = mail.Html ?? "<p>" + System.Net.WebUtility.HtmlEncode(mail.Text).Replace("\n", "<br>") + "</p>"
        };
        foreach (var inline in mail.InlineImages ?? [])
        {
            var resource = body.LinkedResources.Add(inline.FileName, inline.Content, ContentType.Parse(inline.ContentType));
            resource.ContentId = inline.ContentId;
            resource.ContentDisposition = new ContentDisposition(ContentDisposition.Inline) { FileName = inline.FileName };
        }
        foreach (var attachment in mail.Attachments ?? [])
            body.Attachments.Add(attachment.Name, attachment.Content, ContentType.Parse(attachment.ContentType));
        message.Body = body.ToMessageBody();

        using var smtp = new MailKit.Net.Smtp.SmtpClient { Timeout = 30000 };
        var certCallback = SmtpTlsCertificateValidator.CreateCallback(config, environment, logger, effective.Host);
        if (certCallback is not null)
            smtp.ServerCertificateValidationCallback = certCallback;

        var secureOptions = !effective.EnableSsl
            ? SecureSocketOptions.None
            : effective.Port == 465
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;

        await smtp.ConnectAsync(effective.Host, effective.Port, secureOptions, ct);
        if (!string.IsNullOrWhiteSpace(effective.Username))
            await smtp.AuthenticateAsync(effective.Username, effective.Password ?? string.Empty, ct);
        await smtp.SendAsync(message, ct);
        // The relay has accepted the message. A disconnect failure must not trigger a resend.
        try
        {
            await smtp.DisconnectAsync(true, ct);
        }
        catch (Exception ex) when (ex is IOException or SmtpProtocolException or SmtpCommandException or OperationCanceledException)
        {
            logger.LogDebug("SMTP disconnect did not finish after the relay accepted the message ({ErrorType}).", ex.GetType().Name);
        }
    }

    private ResolvedEmailSenderConfig? ResolveFromConfigurationOnly()
    {
        var host = config["Recruitment:Smtp:Host"];
        var from = config["Recruitment:Smtp:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from)) return null;
        return new ResolvedEmailSenderConfig(
            Host: host.Trim(),
            Port: config.GetValue("Recruitment:Smtp:Port", 587),
            EnableSsl: true,
            Username: config["Recruitment:Smtp:Username"],
            Password: config["Recruitment:Smtp:Password"],
            FromEmail: from.Trim(),
            FromName: string.IsNullOrWhiteSpace(config["Recruitment:Smtp:FromName"]) ? "HQHRMS" : config["Recruitment:Smtp:FromName"]!.Trim(),
            ReplyTo: config["Recruitment:Smtp:ReplyTo"],
            Source: "ServerConfig");
    }
}
