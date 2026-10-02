using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace HrmsLogin.Services;

/// <summary>Protects new identity/statutory values; conversion copies ciphertext unchanged.</summary>
public sealed class PersonalDataProtector(IDataProtectionProvider provider, IWebHostEnvironment environment)
{
    private readonly IDataProtector _protector = provider.CreateProtector("HRMS.PersonalData.v1");
    private static readonly object Gate = new();
    public byte[]? Encrypt(string? value) => string.IsNullOrWhiteSpace(value) ? null : _protector.Protect(Encoding.UTF8.GetBytes(value.Trim()));

    /// <summary>How long a duplicate-identity acknowledgement token stays valid.</summary>
    public static readonly TimeSpan DuplicateAcknowledgementLifetime = TimeSpan.FromHours(2);

    private ITimeLimitedDataProtector DuplicateAcknowledgementProtector(long companyId) =>
        provider.CreateProtector("HRMS.AddEmployee.DuplicateIdentityAcknowledgement.v1", companyId.ToString(System.Globalization.CultureInfo.InvariantCulture))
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
        // Store a random HMAC key protected by the existing deployment data-protection keys.
        // Never put the key in the application settings table or source control.
        var path = Path.Combine(environment.ContentRootPath, ".data-protection", "identity-index.key");
        byte[] key;
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path))
            {
                var protectedKey = _protector.Protect(RandomNumberGenerator.GetBytes(32));
                // Publish a complete key atomically; another app process may initialize it too.
                var temporary=path+"."+Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllBytes(temporary,protectedKey);
                    if(!OperatingSystem.IsWindows())File.SetUnixFileMode(temporary,UnixFileMode.UserRead|UnixFileMode.UserWrite);
                    try{File.Move(temporary,path,false);}catch(IOException)when(File.Exists(path)){ /* The other process won. */ }
                }
                finally{if(File.Exists(temporary))File.Delete(temporary);}
            }
            key = _protector.Unprotect(File.ReadAllBytes(path));
        }
        try { return HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(string.Concat(value.Where(char.IsLetterOrDigit)).ToUpperInvariant())); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
