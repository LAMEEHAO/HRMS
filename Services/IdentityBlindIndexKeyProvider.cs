using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace HrmsLogin.Services;

/// <summary>
/// Provides one deployment-wide HMAC key for searchable identity fingerprints.
/// The key is protected by the shared Data Protection ring and kept in the existing
/// global system-settings table, so every HRMS instance creates identical blind indexes.
/// </summary>
public sealed class IdentityBlindIndexKeyProvider
{
    private const string SettingKey = "security.identity_blind_index_key";
    private readonly string _connectionString;
    private readonly string _legacyPath;
    private readonly IDataProtector _protector;
    private readonly IDataProtector _legacyProtector;
    private readonly object _gate = new();
    private byte[]? _cached;

    public IdentityBlindIndexKeyProvider(
        IConfiguration configuration,
        IDataProtectionProvider protectionProvider,
        IWebHostEnvironment environment)
        : this(configuration.GetConnectionString("HRMS")
            ?? throw new InvalidOperationException("Connection string 'HRMS' is not configured."),
            protectionProvider,
            environment.ContentRootPath)
    {
    }

    public IdentityBlindIndexKeyProvider(
        string connectionString,
        IDataProtectionProvider protectionProvider,
        string contentRootPath)
    {
        _connectionString = connectionString;
        _legacyPath = Path.Combine(contentRootPath, ".data-protection", "identity-index.key");
        _protector = protectionProvider.CreateProtector("HRMS.PersonalData.v1");
        var legacyProvider = DataProtectionProvider.Create(
            new DirectoryInfo(Path.GetDirectoryName(_legacyPath)!),
            options => options.SetApplicationName(
                contentRootPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar));
        _legacyProtector = legacyProvider.CreateProtector("HRMS.PersonalData.v1");
    }

    public byte[] GetKey()
    {
        lock (_gate)
        {
            _cached ??= LoadOrCreate();
            return _cached.ToArray();
        }
    }

    private byte[] LoadOrCreate()
    {
        using var connection = new SqlConnection(_connectionString);
        connection.Open();
        using var transaction = connection.BeginTransaction(System.Data.IsolationLevel.Serializable);

        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = """
            SELECT value_json
            FROM dbo.system_settings WITH (UPDLOCK, HOLDLOCK)
            WHERE company_id IS NULL AND setting_key = @key AND deleted_at IS NULL;
            """;
        select.Parameters.AddWithValue("@key", SettingKey);
        var existing = select.ExecuteScalar() as string;
        if (!string.IsNullOrWhiteSpace(existing))
        {
            transaction.Commit();
            return Unprotect(existing);
        }

        var secret = ReadLegacyKey() ?? RandomNumberGenerator.GetBytes(32);
        try
        {
            var json = JsonSerializer.Serialize(new ProtectedKey(Convert.ToBase64String(_protector.Protect(secret))));
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT dbo.system_settings
                    (id, company_id, setting_key, value_json, description, is_sensitive, is_active,
                     is_override, created_at, updated_at, created_by, updated_by, deleted_at)
                VALUES
                    (NEXT VALUE FOR dbo.seq_system_settings, NULL, @key, @json,
                     N'Deployment-wide protected HMAC key for identity duplicate detection.',
                     1, 1, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), NULL, NULL, NULL);
                """;
            insert.Parameters.AddWithValue("@key", SettingKey);
            insert.Parameters.AddWithValue("@json", json);
            insert.ExecuteNonQuery();
            transaction.Commit();
            return secret.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secret);
        }
    }

    private byte[]? ReadLegacyKey()
    {
        if (!File.Exists(_legacyPath)) return null;
        try { return _legacyProtector.Unprotect(File.ReadAllBytes(_legacyPath)); }
        catch (CryptographicException) { return null; }
    }

    private byte[] Unprotect(string json)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<ProtectedKey>(json);
            if (string.IsNullOrWhiteSpace(payload?.Value)) throw new CryptographicException("Identity key metadata is empty.");
            var key = _protector.Unprotect(Convert.FromBase64String(payload.Value));
            if (key.Length < 32) throw new CryptographicException("Identity key is too short.");
            return key;
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            throw new CryptographicException("The shared identity key is invalid.", exception);
        }
    }

    private sealed record ProtectedKey(string Value);
}
