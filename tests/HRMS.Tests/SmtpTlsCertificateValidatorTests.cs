using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using HrmsLogin.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace HRMS.Tests;

public sealed class SmtpTlsCertificateValidatorTests
{
    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "HRMS.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static X509Certificate2 CreateEphemeralCertificate()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=mail.test.local", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-60), DateTimeOffset.UtcNow.AddDays(-1));
    }

    private static string FormatWithColonsLowercase(string sha256) =>
        string.Join(":", Enumerable.Range(0, sha256.Length / 2).Select(i => sha256.Substring(i * 2, 2).ToLowerInvariant()));

    [Fact]
    public void Valid_certificate_with_no_ssl_errors_is_accepted_without_pin_or_bypass()
    {
        using var cert = CreateEphemeralCertificate();

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [],
            SslPolicyErrors.None,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [],
            out var acceptedViaPin,
            out var acceptedViaDevBypass);

        Assert.True(accepted);
        Assert.False(acceptedViaPin);
        Assert.False(acceptedViaDevBypass);
    }

    [Fact]
    public void Expired_certificate_with_matching_pinned_sha256_is_accepted_in_production()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);
        var formattedPin = FormatWithColonsLowercase(sha256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid, X509ChainStatusFlags.RevocationStatusUnknown],
            SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [formattedPin],
            out var acceptedViaPin,
            out var acceptedViaDevBypass);

        Assert.True(accepted);
        Assert.True(acceptedViaPin);
        Assert.False(acceptedViaDevBypass);
    }

    [Fact]
    public void Expired_certificate_with_mismatched_pin_is_rejected()
    {
        using var cert = CreateEphemeralCertificate();
        var otherPin = new string('A', 64);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid],
            SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [otherPin],
            out var acceptedViaPin,
            out _);

        Assert.False(accepted);
        Assert.False(acceptedViaPin);
    }

    [Fact]
    public void Hostname_mismatch_is_rejected_even_when_sha256_pin_matches()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid],
            SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [sha256],
            out var acceptedViaPin,
            out _);

        Assert.False(accepted);
        Assert.False(acceptedViaPin);
    }

    [Fact]
    public void Untrusted_root_chain_status_is_rejected_even_when_sha256_pin_matches()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid, X509ChainStatusFlags.UntrustedRoot],
            SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [sha256],
            out var acceptedViaPin,
            out _);

        Assert.False(accepted);
        Assert.False(acceptedViaPin);
    }

    [Fact]
    public void CreateCallback_returns_null_when_no_pin_and_no_dev_bypass()
    {
        var config = new ConfigurationBuilder().Build();
        var callback = SmtpTlsCertificateValidator.CreateCallback(
            config,
            new FakeHostEnvironment(Environments.Production),
            logger: null,
            "mail.example.com");

        Assert.Null(callback);
    }

    [Fact]
    public void AcceptAnyCertificate_is_honored_in_development_and_ignored_in_production()
    {
        using var cert = CreateEphemeralCertificate();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [SmtpTlsCertificateValidator.AcceptAnyCertificateKey] = "true"
            })
            .Build();

        var prodCallback = SmtpTlsCertificateValidator.CreateCallback(
            config,
            new FakeHostEnvironment(Environments.Production),
            logger: null,
            "mail.example.com");
        Assert.Null(prodCallback);

        var devCallback = SmtpTlsCertificateValidator.CreateCallback(
            config,
            new FakeHostEnvironment(Environments.Development),
            logger: null,
            "mail.example.com");
        Assert.NotNull(devCallback);
        Assert.True(devCallback!(new object(), cert, null, SslPolicyErrors.RemoteCertificateNameMismatch));
    }

    [Fact]
    public void ParseThumbprints_normalizes_valid_sha256_and_rejects_invalid_entries()
    {
        var validA = "00:86:85:a3:cc:22:33:fb:e7:85:99:b2:66:00:db:78:25:94:ab:7d:6b:de:5a:1a:35:31:be:0b:3f:0e:ad:7e";
        var validB = new string('b', 64);
        var parsed = SmtpTlsCertificateValidator.ParseThumbprints($"{validA}; short123, not-hex!, {validB}, {validA}");

        Assert.Equal(2, parsed.Count);
        Assert.Equal("008685A3CC2233FBE78599B26600DB782594AB7D6BDE5A1A3531BE0B3F0EAD7E", parsed[0]);
        Assert.Equal(new string('B', 64), parsed[1]);
    }

    [Fact]
    public void Allowlisted_host_mail_oriq_com_with_name_mismatch_and_expiry_is_accepted_when_pin_matches()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid],
            SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [sha256],
            out var acceptedViaPin,
            out var acceptedViaDevBypass,
            host: "mail.oriq.com",
            pinnedHosts: ["mail.i-ruma.com", "mail.oriq.com"]);

        Assert.True(accepted);
        Assert.True(acceptedViaPin);
        Assert.False(acceptedViaDevBypass);
    }

    [Fact]
    public void Allowlisted_host_mail_iruma_com_with_expiry_only_is_accepted_when_pin_matches()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid],
            SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [sha256],
            out var acceptedViaPin,
            out _,
            host: "MAIL.I-RUMA.COM",
            pinnedHosts: ["mail.i-ruma.com", "mail.oriq.com"]);

        Assert.True(accepted);
        Assert.True(acceptedViaPin);
    }

    [Fact]
    public void Unlisted_host_is_rejected_even_when_pin_matches()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid],
            SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [sha256],
            out var acceptedViaPin,
            out _,
            host: "mail.other.com",
            pinnedHosts: ["mail.i-ruma.com", "mail.oriq.com"]);

        Assert.False(accepted);
        Assert.False(acceptedViaPin);
    }

    [Fact]
    public void Allowlisted_host_with_untrusted_root_is_rejected_even_when_pin_matches()
    {
        using var cert = CreateEphemeralCertificate();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);

        var accepted = SmtpTlsCertificateValidator.Evaluate(
            cert,
            [X509ChainStatusFlags.NotTimeValid, X509ChainStatusFlags.UntrustedRoot],
            SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateChainErrors,
            allowAnyInDevelopment: false,
            pinnedSha256Thumbprints: [sha256],
            out var acceptedViaPin,
            out _,
            host: "mail.oriq.com",
            pinnedHosts: ["mail.i-ruma.com", "mail.oriq.com"]);

        Assert.False(accepted);
        Assert.False(acceptedViaPin);
    }

    [Fact]
    public void ParseHosts_trims_and_deduplicates_case_insensitively()
    {
        var parsed = SmtpTlsCertificateValidator.ParseHosts(" mail.i-ruma.com ; MAIL.ORIQ.COM, mail.I-RUMA.com , ");

        Assert.Equal(2, parsed.Count);
        Assert.Equal("mail.i-ruma.com", parsed[0]);
        Assert.Equal("MAIL.ORIQ.COM", parsed[1]);
    }
}
