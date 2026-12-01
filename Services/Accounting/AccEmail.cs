using MailKit.Security;
using MimeKit;

namespace HrmsLogin.Services;

public interface IAccEmailService
{
    Task SendAsync(string to, string subject, string body, byte[] pdf, string fileName);
    Task SendAsync(string to, string subject, string body, byte[] pdf, string fileName, long? companyId) =>
        SendAsync(to, subject, body, pdf, fileName);
}

public sealed class SmtpAccEmailService(
    IConfiguration config,
    ICompanyEmailSettingsService? companyEmailSettings = null,
    IHostEnvironment? environment = null) : IAccEmailService
{
    public Task SendAsync(string to, string subject, string body, byte[] pdf, string fileName) =>
        SendAsync(to, subject, body, pdf, fileName, companyId: null);

    public async Task SendAsync(string to, string subject, string body, byte[] pdf, string fileName, long? companyId)
    {
        var effective = companyEmailSettings != null
            ? await companyEmailSettings.ResolveEffectiveAsync(companyId, preferAccountingFallback: true)
            : ResolveFromConfigurationOnly();

        if (effective is null)
            throw new InvalidOperationException("Outgoing email sender and SMTP host are not configured.");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(effective.FromName, effective.FromEmail));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        if (!string.IsNullOrWhiteSpace(effective.ReplyTo))
            message.ReplyTo.Add(MailboxAddress.Parse(effective.ReplyTo));

        var builder = new BodyBuilder { TextBody = body };
        builder.Attachments.Add(fileName, pdf, ContentType.Parse("application/pdf"));
        message.Body = builder.ToMessageBody();

        using var client = new MailKit.Net.Smtp.SmtpClient { Timeout = 30000 };
        var certCallback = SmtpTlsCertificateValidator.CreateCallback(config, environment, logger: null, effective.Host);
        if (certCallback is not null)
            client.ServerCertificateValidationCallback = certCallback;

        var secureOptions = !effective.EnableSsl
            ? SecureSocketOptions.None
            : effective.Port == 465
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;

        await client.ConnectAsync(effective.Host, effective.Port, secureOptions);
        if (!string.IsNullOrWhiteSpace(effective.Username))
            await client.AuthenticateAsync(effective.Username, effective.Password ?? string.Empty);
        await client.SendAsync(message);
        await client.DisconnectAsync(true);
    }

    private ResolvedEmailSenderConfig? ResolveFromConfigurationOnly()
    {
        var host = config["Smtp:Host"];
        var from = config["Smtp:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from)) return null;
        return new ResolvedEmailSenderConfig(
            Host: host.Trim(),
            Port: config.GetValue("Smtp:Port", 587),
            EnableSsl: config.GetValue("Smtp:EnableSsl", true),
            Username: config["Smtp:User"],
            Password: config["Smtp:Password"],
            FromEmail: from.Trim(),
            FromName: "HQHRMS",
            ReplyTo: null,
            Source: "ServerConfig");
    }
}