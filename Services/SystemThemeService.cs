using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Options;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

public static class SystemThemes
{
    public const string Default = "blue";
    public const string Custom = "custom";
    public const string DefaultCustomColor = "#4358ed";

    public static readonly IReadOnlyList<string> All = [Default, "green", "brown", "black"];

    public static readonly IReadOnlyList<string> Palette =
    [
        "#4358ed", "#2457a6", "#1d6f8a", "#168c91", "#198754",
        "#4f942e", "#7c8f2e", "#b7791f", "#c25b2a", "#b73b45",
        "#9f365f", "#7a3f91", "#5e4aa8", "#98613f", "#6d5145",
        "#52606d", "#343b48", "#17233b"
    ];

    public static bool IsAllowed(string? theme) =>
        All.Append(Custom).Contains(theme?.Trim().ToLowerInvariant() ?? string.Empty, StringComparer.Ordinal);

    public static string Normalize(string? theme)
    {
        var normalized = theme?.Trim().ToLowerInvariant();
        return IsAllowed(normalized) ? normalized! : Default;
    }

    public static bool IsValidColor(string? color) =>
        !string.IsNullOrWhiteSpace(color) && Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$");

    public static string NormalizeColor(string? color) =>
        IsValidColor(color) ? color!.ToLowerInvariant() : DefaultCustomColor;
}

public sealed record SystemThemeState(string Theme, string CustomColor)
{
    public bool IsCustom => string.Equals(Theme, SystemThemes.Custom, StringComparison.Ordinal);

    public string CustomColorRgb => string.Join(", ", new[]
    {
        Convert.ToInt32(CustomColor[1..3], 16),
        Convert.ToInt32(CustomColor[3..5], 16),
        Convert.ToInt32(CustomColor[5..7], 16)
    });
}

public interface ISystemThemeService
{
    Task<string> GetThemeAsync(CancellationToken cancellationToken = default);
    Task<SystemThemeState> GetThemeStateAsync(CancellationToken cancellationToken = default);
    Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken cancellationToken = default);
    Task SetCompanyThemeAsync(
        long companyId,
        string theme,
        string? customColor,
        long? userId,
        CancellationToken cancellationToken = default);
}

public sealed class SystemThemeService(
    HrmsDbContext db,
    IHrmsAuditWriter? audit = null,
    IMemoryCache? cache = null,
    ISettingsCacheSignal? settingsCacheSignal = null,
    IOptions<NavigationOptions>? navigationOptions = null) : ISystemThemeService
{
    private const string SettingKey = "ui.theme";

    public async Task<string> GetThemeAsync(CancellationToken cancellationToken = default) =>
        (await GetThemeStateAsync(cancellationToken)).Theme;

    public Task<SystemThemeState> GetThemeStateAsync(CancellationToken cancellationToken = default) =>
        GetThemeAsync(null, cancellationToken);

    public Task<SystemThemeState> GetCompanyThemeAsync(long companyId, CancellationToken cancellationToken = default) =>
        GetThemeAsync(companyId, cancellationToken);

    private async Task<SystemThemeState> GetThemeAsync(long? companyId, CancellationToken cancellationToken)
    {
        var cacheSeconds = navigationOptions?.Value.CacheSeconds ?? 60;
        var cacheKey = cache is not null && cacheSeconds > 0
            ? $"hrms:theme:v{settingsCacheSignal?.Version ?? 0}:{companyId?.ToString(CultureInfo.InvariantCulture) ?? "global"}"
            : null;
        if (cacheKey is not null && cache!.TryGetValue(cacheKey, out SystemThemeState? cachedState) && cachedState is not null)
        {
            return cachedState;
        }

        SystemThemeState CacheAndReturn(SystemThemeState state)
        {
            if (cacheKey is not null)
            {
                cache!.Set(cacheKey, state, TimeSpan.FromSeconds(Math.Clamp(cacheSeconds, 1, 300)));
            }
            return state;
        }

        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;

        try
        {
            if (openedHere) await connection.OpenAsync(cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT TOP (1) value_json
                FROM dbo.system_settings
                WHERE (company_id = @companyId OR company_id IS NULL)
                  AND setting_key = @settingKey
                  AND is_active = 1
                  AND deleted_at IS NULL
                ORDER BY CASE WHEN company_id IS NULL THEN 1 ELSE 0 END, COALESCE(updated_at, created_at) DESC, id DESC;
                """;
            command.Parameters.Add(new SqlParameter("@settingKey", SettingKey));

            command.Parameters.Add(new SqlParameter("@companyId", SqlDbType.BigInt) { Value = (object?)companyId ?? DBNull.Value });

            var storedValue = await command.ExecuteScalarAsync(cancellationToken) as string;
            if (string.IsNullOrWhiteSpace(storedValue)) return CacheAndReturn(DefaultState());

            try
            {
                using var document = JsonDocument.Parse(storedValue);
                if (document.RootElement.ValueKind == JsonValueKind.Object &&
                    document.RootElement.TryGetProperty("theme", out var themeProperty))
                {
                    var theme = SystemThemes.Normalize(themeProperty.GetString());
                    var customColor = document.RootElement.TryGetProperty("customColor", out var colorProperty)
                        ? SystemThemes.NormalizeColor(colorProperty.GetString())
                        : SystemThemes.DefaultCustomColor;
                    return CacheAndReturn(new SystemThemeState(theme, customColor));
                }

                if (document.RootElement.ValueKind == JsonValueKind.String)
                {
                    return CacheAndReturn(new SystemThemeState(
                        SystemThemes.Normalize(document.RootElement.GetString()),
                        SystemThemes.DefaultCustomColor));
                }
            }
            catch (JsonException)
            {
                // Supports an older plain-string value if one was entered by an administrator.
                return CacheAndReturn(new SystemThemeState(
                    SystemThemes.Normalize(storedValue.Trim('"')),
                    SystemThemes.DefaultCustomColor));
            }

            return CacheAndReturn(DefaultState());
        }
        catch (SqlException)
        {
            // Theme lookup must never prevent the authentication pages from loading.
            return DefaultState();
        }
        finally
        {
            if (openedHere && connection.State == ConnectionState.Open)
            {
                await connection.CloseAsync();
            }
        }
    }

    public async Task SetCompanyThemeAsync(
        long companyId,
        string theme,
        string? customColor,
        long? userId,
        CancellationToken cancellationToken = default)
    {
        if (!SystemThemes.IsAllowed(theme))
        {
            throw new ArgumentOutOfRangeException(nameof(theme), "Unknown HRMS colour theme.");
        }

        var normalized = SystemThemes.Normalize(theme);
        if (string.Equals(normalized, SystemThemes.Custom, StringComparison.Ordinal) &&
            !SystemThemes.IsValidColor(customColor))
        {
            throw new ArgumentOutOfRangeException(nameof(customColor), "Choose a valid six-digit colour.");
        }

        var normalizedColor = SystemThemes.NormalizeColor(customColor);
        // SQL Server's ISJSON check in this schema accepts an object/array,
        // rather than a top-level JSON string scalar.
        var valueJson = JsonSerializer.Serialize(new
        {
            theme = normalized,
            customColor = normalizedColor
        });
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction =
                await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                DECLARE @settingId bigint, @oldValue nvarchar(max);
                DECLARE @inserted TABLE (id bigint);

                SELECT TOP (1) @settingId = id, @oldValue = value_json
                FROM dbo.system_settings WITH (UPDLOCK, HOLDLOCK)
                WHERE company_id = @companyId
                  AND setting_key = @settingKey
                  AND deleted_at IS NULL
                ORDER BY COALESCE(updated_at, created_at) DESC, id DESC;

                IF @settingId IS NULL
                BEGIN
                    INSERT INTO dbo.system_settings
                        (company_id, setting_key, value_json, description, is_sensitive,
                         is_active, is_override, created_at, updated_at, created_by, updated_by, deleted_at)
                    OUTPUT inserted.id INTO @inserted
                    VALUES
                        (@companyId, @settingKey, @valueJson,
                         N'Colour palette for this company.', 0,
                         1, 1, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), @userId, @userId, NULL);
                    SELECT @settingId = id FROM @inserted;
                END
                ELSE
                BEGIN
                    UPDATE dbo.system_settings
                    SET value_json = @valueJson,
                        description = N'Colour palette for this company.',
                        is_active = 1,
                        is_override = 1,
                        updated_at = SYSDATETIMEOFFSET(),
                        updated_by = @userId
                    WHERE id = @settingId;
                END;

                SELECT @settingId, @oldValue;
                """;
            command.Parameters.Add(new SqlParameter("@settingKey", SettingKey));
            command.Parameters.Add(new SqlParameter("@companyId", SqlDbType.BigInt) { Value = companyId });
            command.Parameters.Add(new SqlParameter("@valueJson", valueJson));
            command.Parameters.Add(new SqlParameter("@userId", (object?)userId ?? DBNull.Value));

            long settingId;
            string? oldValue;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                if (!await reader.ReadAsync(cancellationToken))
                    throw new InvalidOperationException("The company palette could not be saved.");

                settingId = reader.GetInt64(0);
                oldValue = reader.IsDBNull(1) ? null : reader.GetString(1);
            }

            if (audit is not null && oldValue != valueJson)
            {
                audit.Record(
                    "SystemSetting",
                    oldValue is null ? AuditAction.Create : AuditAction.Update,
                    settingId,
                    "Updated company HRMS colour theme.",
                    new { Code = "UI_THEME", CompanyId = companyId, Theme = normalized, CustomColor = normalizedColor });
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            settingsCacheSignal?.Invalidate();
        });
    }

    private static SystemThemeState DefaultState() =>
        new(SystemThemes.Default, SystemThemes.DefaultCustomColor);
}
