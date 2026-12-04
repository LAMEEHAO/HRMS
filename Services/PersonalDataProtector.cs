using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace HrmsLogin.Services;

/// <summary>Protects new identity/statutory values; conversion copies ciphertext unchanged.</summary>
public sealed class PersonalDataProtector
{
    private readonly IDataProtectionProvider _provider;
    private readonly IDataProtector _protector;
    private readonly IdentityBlindIndexKeyProvider? _blindIndexKeys;
    private readonly IWebHostEnvironment? _legacyEnvironment;

    public PersonalDataProtector(IDataProtectionProvider provider, IdentityBlindIndexKeyProvider blindIndexKeys)
    {
        _provider = provider;
        _protector = provider.CreateProtector("HRMS.PersonalData.v1");
        _blindIndexKeys = blindIndexKeys;
    }

    // Used only by the standalone lifecycle verifier. Keeping this constructor private
    // leaves exactly one public constructor for ASP.NET Core dependency injection.
    private PersonalDataProtector(IDataProtectionProvider provider, IWebHostEnvironment environment)
    {
        _provider = provider;
        _protector = provider.CreateProtector("HRMS.PersonalData.v1");
        _legacyEnvironment = environment;
    }

    public static PersonalDataProtector CreateForStandaloneVerifier(
        IDataProtectionProvider provider,
        IWebHostEnvironment environment) => new(provider, environment);
    public IDataProtector CreateProtector(string purpose) => _provider.CreateProtector(purpose);
    public IDataProtector CreateProtector(string purpose, params string[] subPurposes) => _provider.CreateProtector(purpose, subPurposes);
    public byte[]? Encrypt(string? value) => string.IsNullOrWhiteSpace(value) ? null : _protector.Protect(Encoding.UTF8.GetBytes(value.Trim()));

    /// <summary>Call only after sensitive-view and record authorization. Never log the result.</summary>
    public string DecryptForAuthorizedView(byte[]? ciphertext)
    {
        if (ciphertext is not { Length: > 0 }) return "Not provided";
        try
        {
            var plain = _protector.Unprotect(ciphertext);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (CryptographicException)
        {
            return "Protected value unavailable — encryption key or record needs review";
        }
    }

    /// <summary>How long a duplicate-identity acknowledgement token stays valid.</summary>
    public static readonly TimeSpan DuplicateAcknowledgementLifetime = TimeSpan.FromHours(2);

    private ITimeLimitedDataProtector DuplicateAcknowledgementProtector(long companyId) =>
        _provider.CreateProtector("HRMS.AddEmployee.DuplicateIdentityAcknowledgement.v1", companyId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToTimeLimitedDataProtector();

    /// <summary>
    /// An opaque, time-limited token that acknowledges exactly one identity (by its blind
    /// index) in one company. It is issued when the duplicate warning is raised and is
    /// accepted only for the same identity, so editing the identity voids it.
    /// </summary>
    public string DuplicateAcknowledgementToken(byte[] blindIndex, long companyId) =>
        WebEncoders.Base64UrlEncode(DuplicateAcknowledgementProtector(companyId).Protect(blindIndex, DuplicateAcknowledgementLifetime));

    public bool MatchesDuplicateAcknowledgement(string? token, byte[] blindIndex, long companyId)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 1024) return false;
        try
        {
            var acknowledged = DuplicateAcknowledgementProtector(companyId).Unprotect(WebEncoders.Base64UrlDecode(token), out _);
            return CryptographicOperations.FixedTimeEquals(acknowledged, blindIndex);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false; // Tampered, expired or from another company/key ring.
        }
    }
    public byte[] BlindIndex(string value)
    {
        var key = _blindIndexKeys?.GetKey() ?? LoadLegacyKey();
        try { return HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant())); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public byte[]? CombinedIdentityKey(byte[]? icBlindIndex, byte[]? passportBlindIndex)
    {
        if (icBlindIndex is { Length: > 0 } && passportBlindIndex is { Length: > 0 })
        {
            var combined = new byte[icBlindIndex.Length + passportBlindIndex.Length];
            Buffer.BlockCopy(icBlindIndex, 0, combined, 0, icBlindIndex.Length);
            Buffer.BlockCopy(passportBlindIndex, 0, combined, icBlindIndex.Length, passportBlindIndex.Length);
            return SHA256.HashData(combined);
        }
        return icBlindIndex is { Length: > 0 } ? icBlindIndex : passportBlindIndex;
    }

    private byte[] LoadLegacyKey()
    {
        if (_legacyEnvironment is null) throw new InvalidOperationException("The shared identity key provider is unavailable.");
        var path = Path.Combine(_legacyEnvironment.ContentRootPath, ".data-protection", "identity-index.key");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            try
            {
                return _protector.Unprotect(File.ReadAllBytes(path));
            }
            catch (CryptographicException)
            {
                // Key was protected under a different key ring or ephemeral test provider. Regenerate.
            }
        }
        var newKey = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, _protector.Protect(newKey));
        return newKey;
    }
}
