using HrmsLogin.Services;
using MailKit.Net.Smtp;
using Xunit;

namespace HrmsLogin.Tests;

public sealed class RecruitmentOutboxSignalTests
{
    [Fact]
    public async Task Notify_WakesWaitingOutboxImmediately()
    {
        var signal = new RecruitmentOutboxSignal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var waiting = signal.WaitAsync(TimeSpan.FromMinutes(1), timeout.Token);
        signal.Notify();

        Assert.True(await waiting);
    }
    [Fact]
    public void Public_link_placeholders_are_expanded_when_only_html_contains_them()
    {
        var mail = new RecruitmentMail("employee@example.invalid", "Welcome", "Set up your account.",
            Html: "<a href=\"{{RECRUITMENT_PUBLIC_URL}}/ResetPassword?token={{PASSWORD_SETUP_TOKEN}}\">Set up HRMS</a>");
        Assert.True(RecruitmentOutboxWorker.HasPublicUrlPlaceholder(mail));
        var resolved = RecruitmentOutboxWorker.ExpandPlaceholder(mail, "{{RECRUITMENT_PUBLIC_URL}}", "https://hrms.example.invalid");
        resolved = RecruitmentOutboxWorker.ExpandPlaceholder(resolved, "{{PASSWORD_SETUP_TOKEN}}", "sample-token");
        Assert.Contains("https://hrms.example.invalid/ResetPassword?token=sample-token", resolved.Html);
        Assert.DoesNotContain("{{", resolved.Html);
        Assert.Equal(mail.Body, resolved.Body);
    }

    [Theory]
    [InlineData(421, true)]
    [InlineData(550, false)]
    public void Relay_errors_report_the_status_without_exposing_the_relay_message(int status, bool retry)
    {
        var failure = new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, (SmtpStatusCode)status,
            "Private relay message with recipient details");
        Assert.Equal(retry, RecruitmentOutboxWorker.CanRetryDelivery(failure));
        var detail = RecruitmentOutboxWorker.SafeDeliveryError(failure, retry);
        Assert.Contains(status.ToString(), detail);
        Assert.DoesNotContain("recipient details", detail);
        Assert.Equal(retry, detail.Contains("retry automatically"));
    }
}
