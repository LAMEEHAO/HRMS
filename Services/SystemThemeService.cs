using System.Data;
using System.Text.Json;
using HrmsLogin.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public static class SystemThemes
{
    public const string Default = "blue";

    public static readonly IReadOnlyList<string> All = [Default, "green", "brown", "black"];

    public static bool IsAllowed(string? theme) =>
        All.Contains(theme?.Trim().ToLowerInvariant() ?? string.Empty, StringComparer.Ordinal);

    public static string Normalize(string? theme)
    {
        var normalized = theme?.Trim().ToLowerInvariant();
        return IsAllowed(normalized) ? normalized! : Default;
    }
}

public interface ISystemThemeService
{
    Task<string> GetThemeAsync(CancellationToken cancellationToken = default);
    Task SetThemeAsync(string theme, string? userId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Persists the active visual theme as a global HRMS setting. The value is
/// deliberately server-side so anonymous pages (including Login) receive the
/// same theme and no authentication state is kept in browser storage.
/// </summary>
public sealed class SystemThemeService(HrmsDbContext db) : ISystemThemeService
{
    private const string SettingKey = "ui.theme";

    public async Task<string> GetThemeAsync(CancellationToken cancellationToken = default)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;

        try
        {
            if (openedHere) await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT TOP (1) value_json
                FROM dbo.system_settings
                WHERE company_id IS NULL
                  AND setting_key = @settingKey
                  AND is_active = 1
                  AND deleted_at IS NULL
                ORDER BY COALESCE(updated_at, created_at) DESC, id DESC;
                """;
            command.Parameters.Add(new SqlParameter("@settingKey", SettingKey));

            var storedValue = await command.ExecuteScalarAsync(cancellationToken) as string;
            if (string.IsNullOrWhiteSpace(storedValue)) return SystemThemes.Default;

            try
            {
                using var document = JsonDocument.Parse(storedValue);
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty("theme", out var themeProperty))
                {
                    return SystemThemes.Normalize(themeProperty.GetString());
                }

                if (document.RootElement.ValueKind == JsonValueKind.String)
                {
                    return SystemThemes.Normalize(document.RootElement.GetString());
                }
            }
            catch (JsonException)
            {
                // Supports an older plain-string value if one was entered by an administrator.
                return SystemThemes.Normalize(storedValue.Trim('"'));
            }

            return SystemThemes.Default;
        }
        catch (SqlException)
        {
            // Theme lookup must never prevent the authentication pages from loading.
            return SystemThemes.Default;
        }
        finally
        {
            if (openedHere && connection.State == ConnectionState.Open)
            {
                await connection.CloseAsync();
            }
        }
    }

    public async Task SetThemeAsync(
        string theme,
        string? userId,
        CancellationToken cancellationToken = default)
    {
        if (!SystemThemes.IsAllowed(theme))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), "Unknown HRMS colour theme.");
        }

        var normalized = SystemThemes.Normalize(theme);
        // SQL Server's ISJSON check in this schema accepts an object/array,
        // rather than a top-level JSON string scalar.
        var valueJson = JsonSerializer.Serialize(new { theme = normalized });
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;

        if (openedHere) await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                DECLARE @settingId varchar(40);

                SELECT TOP (1) @settingId = id
                FROM dbo.system_settings WITH (UPDLOCK, HOLDLOCK)
                WHERE company_id IS NULL
                  AND setting_key = @settingKey
                  AND deleted_at IS NULL
                ORDER BY COALESCE(updated_at, created_at) DESC, id DESC;

                IF @settingId IS NULL
                BEGIN
                    DECLARE @nextNumber bigint;

                    IF OBJECT_ID(N'dbo.seq_system_settings', N'SO') IS NOT NULL
                    BEGIN
                        EXEC sys.sp_executesql
                            N'SELECT @result = NEXT VALUE FOR dbo.seq_system_settings;',
                            N'@result bigint OUTPUT',
                            @result = @nextNumber OUTPUT;
                    END
                    ELSE
                    BEGIN
                        SELECT @nextNumber = ISNULL(MAX(TRY_CONVERT(bigint, SUBSTRING(id, 5, 36))), 0) + 1
                        FROM dbo.system_settings WITH (UPDLOCK, HOLDLOCK)
                        WHERE id LIKE 'SYS-%';
                    END;

                    SET @settingId = CONCAT('SYS-', @nextNumber);

                    INSERT INTO dbo.system_settings
                        (id, company_id, setting_key, value_json, description, is_sensitive,
                         is_active, created_at, updated_at, created_by, updated_by, deleted_at)
                    VALUES
                        (@settingId, NULL, @settingKey, @valueJson,
                         N'Global HRMS visual theme selected by a System Developer.', 0,
                         1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), @userId, @userId, NULL);
                END
                ELSE
                BEGIN
                    UPDATE dbo.system_settings
                    SET value_json = @valueJson,
                        description = N'Global HRMS visual theme selected by a System Developer.',
                        is_active = 1,
                        updated_at = SYSDATETIMEOFFSET(),
                        updated_by = @userId
                    WHERE id = @settingId;
                END;

                -- Older databases may have received a SYS-* row before the
                -- standard sequence was introduced. Never leave the sequence
                -- behind the greatest persisted identifier.
                IF OBJECT_ID(N'dbo.seq_system_settings', N'SO') IS NOT NULL
                BEGIN
                    DECLARE @maximumId bigint;
                    DECLARE @lastSequenceValue bigint;
                    SELECT @maximumId = ISNULL(MAX(TRY_CONVERT(bigint, SUBSTRING(id, 5, 36))), 0)
                    FROM dbo.system_settings
                    WHERE id LIKE 'SYS-%';
                    SELECT @lastSequenceValue = TRY_CONVERT(bigint, last_used_value)
                    FROM sys.sequences
                    WHERE object_id = OBJECT_ID(N'dbo.seq_system_settings');

                    IF @lastSequenceValue IS NULL OR @lastSequenceValue < @maximumId
                    BEGIN
                        DECLARE @restartSql nvarchar(200) =
                            N'ALTER SEQUENCE dbo.seq_system_settings RESTART WITH ' +
                            CONVERT(nvarchar(30), @maximumId + 1) + N';';
                        EXEC sys.sp_executesql @restartSql;
                    END;
                END;
                """;
            command.Parameters.Add(new SqlParameter("@settingKey", SettingKey));
            command.Parameters.Add(new SqlParameter("@valueJson", valueJson));
            command.Parameters.Add(new SqlParameter("@userId", (object?)userId ?? DBNull.Value));

            await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
        finally
        {
            if (openedHere && connection.State == ConnectionState.Open)
            {
                await connection.CloseAsync();
            }
        }
    }
}
