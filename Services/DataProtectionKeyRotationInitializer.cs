using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Data.SqlClient;
using System.Text.Json;

namespace HrmsLogin.Services;

/// <summary>
/// Creates one fresh shared key after migrating from workstation-local key rings.
/// Older keys remain available only to read existing protected values; new writes use
/// the rotated database-backed key. The database marker makes the operation idempotent.
/// </summary>
public sealed class DataProtectionKeyRotationInitializer(
    IConfiguration configuration,
    IKeyManager keyManager,
    ILogger<DataProtectionKeyRotationInitializer> logger) : IHostedService
{
    private const string Marker = "security.shared_data_protection_rotation_v1";

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var connectionString = configuration.GetConnectionString("HRMS")
            ?? throw new InvalidOperationException("Connection string 'HRMS' is not configured.");
        using var connection = new SqlConnection(connectionString);
        connection.Open();

        using var exists = connection.CreateCommand();
        exists.CommandText = """
            SELECT COUNT_BIG(*) FROM dbo.system_settings
            WHERE company_id IS NULL AND setting_key = @key AND deleted_at IS NULL AND is_active = 1;
            """;
        exists.Parameters.AddWithValue("@key", Marker);
        if (Convert.ToInt64(exists.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
            return Task.CompletedTask;

        var now = DateTimeOffset.UtcNow;
        var key = keyManager.CreateNewKey(now, now.AddDays(90));
        try
        {
            using var insert = connection.CreateCommand();
            insert.CommandText = """
                IF NOT EXISTS
                (
                    SELECT 1 FROM dbo.system_settings WITH (UPDLOCK, HOLDLOCK)
                    WHERE company_id IS NULL AND setting_key = @key AND deleted_at IS NULL
                )
                INSERT dbo.system_settings
                    (id, company_id, setting_key, value_json, description, is_sensitive, is_active,
                     is_override, created_at, updated_at, created_by, updated_by, deleted_at)
                VALUES
                    (NEXT VALUE FOR dbo.seq_system_settings, NULL, @key, @json,
                     N'One-time marker for migration from local to shared Data Protection keys.',
                     0, 1, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), NULL, NULL, NULL);
                """;
            insert.Parameters.AddWithValue("@key", Marker);
            insert.Parameters.AddWithValue("@json", JsonSerializer.Serialize(new { keyId = key.KeyId, rotatedAt = now }));
            insert.ExecuteNonQuery();
            logger.LogInformation("Created a fresh shared HRMS Data Protection key {KeyId}.", key.KeyId);
        }
        catch
        {
            // The key was already persisted by IKeyManager. Do not revoke it because
            // another instance may already have used it; retrying the marker is safe.
            throw;
        }

        return Task.CompletedTask;
    }
}
