using System.Net;
using System.Net.Mail;

namespace HrmsLogin.Services;

public interface IAccEmailService
{
    Task SendAsync(string to, string subject, string body, byte[] pdf, string fileName);
}

public sealed class SmtpAccEmailService(IConfiguration config) : IAccEmailService
{
    public async Task SendAsync(string to, string subject, string body, byte[] pdf, string fileName)
    {
        var host = config["Smtp:Host"];
        var from = config["Smtp:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
            throw new InvalidOperationException("Smtp:Host and Smtp:From are not configured.");

        using var client = new SmtpClient(host, config.GetValue("Smtp:Port", 587))
        {
            EnableSsl = config.GetValue("Smtp:EnableSsl", true),
        };
        var user = config["Smtp:User"];
        if (!string.IsNullOrEmpty(user))
            client.Credentials = new NetworkCredential(user, config["Smtp:Password"]);

        using var message = new MailMessage(from, to, subject, body);
        using var stream = new MemoryStream(pdf);
        message.Attachments.Add(new Attachment(stream, fileName, "application/pdf"));
        await client.SendMailAsync(message);
    }
}