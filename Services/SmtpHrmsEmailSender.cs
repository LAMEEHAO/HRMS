using MailKit.Security;
using MimeKit;

namespace HrmsLogin.Services;

public sealed class SmtpHrmsEmailSender(IConfiguration config) : IHrmsEmailSender
{
    public Task SendPasswordResetAsync(string email, string resetUrl, CancellationToken ct) =>
        SendAsync(new(email, "Reset your HRMS password", "Use this private link to set your password:\n" + resetUrl + "\nIf you did not request this, ignore this message."), ct);
    public async Task SendAsync(EmailMessage mail, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(config["Recruitment:Smtp:FromName"] ?? "HQHRMS", config["Recruitment:Smtp:From"] ?? throw new InvalidOperationException("SMTP sender is not configured.")));
        message.To.Add(MailboxAddress.Parse(mail.To)); message.Subject = mail.Subject;
        if (!string.IsNullOrWhiteSpace(config["Recruitment:Smtp:ReplyTo"])) message.ReplyTo.Add(MailboxAddress.Parse(config["Recruitment:Smtp:ReplyTo"]!));
        var body = new BodyBuilder { TextBody = mail.Text, HtmlBody = mail.Html ?? "<p>" + System.Net.WebUtility.HtmlEncode(mail.Text).Replace("\n", "<br>") + "</p>" };
        foreach (var attachment in mail.Attachments ?? []) body.Attachments.Add(attachment.Name, attachment.Content, ContentType.Parse(attachment.ContentType));
        message.Body = body.ToMessageBody();
        using var smtp = new MailKit.Net.Smtp.SmtpClient { Timeout = 30000 };
        var port = config.GetValue("Recruitment:Smtp:Port", 587);
        await smtp.ConnectAsync(config["Recruitment:Smtp:Host"] ?? throw new InvalidOperationException("SMTP host is not configured."), port, port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
        if (!string.IsNullOrWhiteSpace(config["Recruitment:Smtp:Username"])) await smtp.AuthenticateAsync(config["Recruitment:Smtp:Username"]!, config["Recruitment:Smtp:Password"] ?? "", ct);
        await smtp.SendAsync(message, ct); await smtp.DisconnectAsync(true, ct);
    }
}
