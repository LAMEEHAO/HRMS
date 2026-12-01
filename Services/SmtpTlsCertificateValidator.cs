using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace HrmsLogin.Services;

/// <summary>
/// Validates SMTP server TLS certificates, supporting an explicit Development-only wildcard bypass
/// and a temporary SHA-256 thumbprint pin (optionally scoped to explicit SMTP hostnames) for an
/// expired certificate whose issuer chain is otherwise trusted.
/// </summary>
public static class SmtpTlsCertificateValidator
{
    public const string AcceptAnyCertificateKey = "Recruitment:Smtp:AcceptAnyCertificate";
    public const string TrustedCertificateThumbprintKey = "Recruitment:Smtp:TrustedCertificateThumbprint";
    public const string TrustedCertificateHostsKey = "Recruitment:Smtp:TrustedCertificateHosts";

    internal const X509ChainStatusFlags AllowedPinnedChainFlags =
        X509ChainStatusFlags.NotTimeValid
        | X509ChainStatusFlags.RevocationStatusUnknown
        | X509ChainStatusFlags.OfflineRevocation;

    public static IReadOnlyList<string> ParseThumbprints(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];

        var results = new List<string>();
        var tokens = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            var normalized = NormalizeThumbprint(token);
            if (normalized is not null && !results.Contains(normalized, StringComparer.Ordinal))
                results.Add(normalized);
        }

        return results;
    }

    public static IReadOnlyList<string> ParseHosts(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];

        var results = new List<string>();
        var tokens = raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            var trimmed = token.Trim();
            if (!string.IsNullOrEmpty(trimmed) && !results.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                results.Add(trimmed);
        }

        return results;
    }

    public static RemoteCertificateValidationCallback? CreateCallback(
        IConfiguration config,
        IHostEnvironment? environment,
        ILogger? logger,
        string host)
    {
        var acceptAnyConfigured = config.GetValue(AcceptAnyCertificateKey, false);
        var allowAnyInDevelopment = false;
        if (acceptAnyConfigured)
        {
            if (environment?.IsDevelopment() == true)
            {
                allowAnyInDevelopment = true;
            }
            else
            {
                logger?.LogWarning("{Key} is set but ignored: it only applies in the Development environment.", AcceptAnyCertificateKey);
            }
        }

        var pinnedThumbprints = ParseThumbprints(config[TrustedCertificateThumbprintKey]);
        var pinnedHosts = ParseHosts(config[TrustedCertificateHostsKey]);
        if (!allowAnyInDevelopment && pinnedThumbprints.Count == 0)
            return null;

        return (_, certificate, chain, sslPolicyErrors) =>
        {
            var accepted = Evaluate(
                certificate,
                chain,
                sslPolicyErrors,
                allowAnyInDevelopment,
                pinnedThumbprints,
                out var acceptedViaPin,
                out var acceptedViaDevBypass,
                host,
                pinnedHosts);

            if (acceptedViaDevBypass)
            {
                logger?.LogWarning(
                    "SMTP server certificate validation is turned OFF ({Key}, Development only). Turn it off once the mail server certificate is renewed.",
                    AcceptAnyCertificateKey);
            }
            else if (acceptedViaPin)
            {
                logger?.LogWarning(
                    "Accepted pinned SMTP TLS certificate for {Host} matching ({ThumbprintKey} / {HostsKey}). Renew the mail server certificate with full SAN coverage and remove these pins.",
                    host,
                    TrustedCertificateThumbprintKey,
                    TrustedCertificateHostsKey);
            }

            return accepted;
        };
    }

    public static bool Evaluate(
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors,
        bool allowAnyInDevelopment,
        IReadOnlyCollection<string> pinnedSha256Thumbprints,
        out bool acceptedViaPin,
        out bool acceptedViaDevBypass,
        string? host = null,
        IReadOnlyCollection<string>? pinnedHosts = null)
    {
        X509ChainStatusFlags[] statuses = chain is { ChainStatus.Length: > 0 }
            ? chain.ChainStatus.Select(s => s.Status).ToArray()
            : [];

        return Evaluate(
            certificate,
            statuses,
            sslPolicyErrors,
            allowAnyInDevelopment,
            pinnedSha256Thumbprints,
            out acceptedViaPin,
            out acceptedViaDevBypass,
            host,
            pinnedHosts);
    }

    internal static bool Evaluate(
        X509Certificate? certificate,
        IReadOnlyCollection<X509ChainStatusFlags> chainStatuses,
        SslPolicyErrors sslPolicyErrors,
        bool allowAnyInDevelopment,
        IReadOnlyCollection<string> pinnedSha256Thumbprints,
        out bool acceptedViaPin,
        out bool acceptedViaDevBypass,
        string? host = null,
        IReadOnlyCollection<string>? pinnedHosts = null)
    {
        acceptedViaPin = false;
        acceptedViaDevBypass = false;

        if (sslPolicyErrors == SslPolicyErrors.None)
            return true;

        if (allowAnyInDevelopment)
        {
            acceptedViaDevBypass = true;
            return true;
        }

        if (pinnedSha256Thumbprints.Count == 0 || certificate is null)
            return false;

        var hasHostAllowlist = pinnedHosts is { Count: > 0 };
        var hostMatchesAllowlist = hasHostAllowlist
            && !string.IsNullOrWhiteSpace(host)
            && pinnedHosts!.Any(h => string.Equals(h.Trim(), host.Trim(), StringComparison.OrdinalIgnoreCase));

        if (hasHostAllowlist && !hostMatchesAllowlist)
            return false;

        if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0)
            return false;

        // Hostname mismatch is permitted only when the target host is explicitly listed in TrustedCertificateHosts.
        if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0 && !hostMatchesAllowlist)
            return false;

        if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateChainErrors) != 0)
        {
            if (chainStatuses.Count == 0)
                return false;

            var hasNotTimeValid = false;
            foreach (var status in chainStatuses)
            {
                if ((status & ~AllowedPinnedChainFlags) != X509ChainStatusFlags.NoError)
                    return false;
                if ((status & X509ChainStatusFlags.NotTimeValid) != 0)
                    hasNotTimeValid = true;
            }

            if (!hasNotTimeValid)
                return false;
        }

        var certHash = GetSha256Thumbprint(certificate);
        if (certHash is null)
            return false;

        var certBytes = Encoding.ASCII.GetBytes(certHash);
        foreach (var pin in pinnedSha256Thumbprints)
        {
            var normalizedPin = NormalizeThumbprint(pin);
            if (normalizedPin is null) continue;
            var pinBytes = Encoding.ASCII.GetBytes(normalizedPin);
            if (CryptographicOperations.FixedTimeEquals(certBytes, pinBytes))
            {
                acceptedViaPin = true;
                return true;
            }
        }

        return false;
    }

    private static string? GetSha256Thumbprint(X509Certificate certificate)
    {
        if (certificate is X509Certificate2 cert2)
            return cert2.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();

        using var copy = new X509Certificate2(certificate);
        return copy.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();
    }

    private static string? NormalizeThumbprint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var sb = new StringBuilder(64);
        foreach (var ch in value)
        {
            if (ch is ' ' or ':' or '-' or '\t' or '\r' or '\n')
                continue;
            if (!Uri.IsHexDigit(ch))
                return null;
            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.Length == 64 ? sb.ToString() : null;
    }
}
