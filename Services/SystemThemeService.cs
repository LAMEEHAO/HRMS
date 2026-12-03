using System.Data;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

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
    Task SetThemeAsync(
        string theme,
        string? customColor,
        long? userId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Persists the active visual theme as a global HRMS setting. The value is
/// deliberately server-side so anonymous pages (including Login) receive the
/// same theme and no authentication state is kept in browser storage.
/// </summary>
public sealed class SystemThemeService(HrmsDbContext db) : ISystemThemeService
{
    private const string SettingKey = "ui.theme";

    public async Task<string> GetThemeAsync(CancellationToken cancellationToken = default) =>
        (await GetThemeStateAsync(cancellationToken)).Theme;

    public async Task<SystemThemeState> GetThemeStateAsync(CancellationToken cancellationToken = default)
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
            if (string.IsNullOrWhiteSpace(storedValue)) return DefaultState();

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
                    return new SystemThemeState(theme, customColor);
                }

                if (document.RootElement.ValueKind == JsonValueKind.String)
                {
                    return new SystemThemeState(
                        SystemThemes.Normalize(document.RootElement.GetString()),
                        SystemThemes.DefaultCustomColor);
                }
            }
            catch (JsonException)
            {
                // Supports an older plain-string value if one was entered by an administrator.
                return new SystemThemeState(
                    SystemThemes.Normalize(storedValue.Trim('"')),
                    SystemThemes.DefaultCustomColor);
            }

            return DefaultState();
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

    public async Task SetThemeAsync(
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
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;

        if (openedHere) await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                DECLARE @settingId bigint;

                SELECT TOP (1) @settingId = id
                FROM dbo.system_settings WITH (UPDLOCK, HOLDLOCK)
                WHERE company_id IS NULL
                  AND setting_key = @settingKey
                  AND deleted_at IS NULL
                ORDER BY COALESCE(updated_at, created_at) DESC, id DESC;

                IF @settingId IS NULL
                BEGIN
                    INSERT INTO dbo.system_settings
                        (company_id, setting_key, value_json, description, is_sensitive,
                         is_active, is_override, created_at, updated_at, created_by, updated_by, deleted_at)
                    VALUES
                        (NULL, @settingKey, @valueJson,
                         N'Global HRMS visual theme configured by an authorized administrator.', 0,
                         1, 0, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET(), @userId, @userId, NULL);
                END
                ELSE
                BEGIN
                    UPDATE dbo.system_settings
                    SET value_json = @valueJson,
                        description = N'Global HRMS visual theme configured by an authorized administrator.',
                        is_active = 1,
                        is_override = 0,
                        updated_at = SYSDATETIMEOFFSET(),
                        updated_by = @userId
                    WHERE id = @settingId;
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

    private static SystemThemeState DefaultState() =>
        new(SystemThemes.Default, SystemThemes.DefaultCustomColor);
}

/// <summary>
/// Resolves configurable permission grants and idempotent seeding for the
/// top-bar global HRMS colour theme switcher.
/// </summary>
public static class SystemThemeAccess
{
    public const string ActionCode = "theme.manage";
    public const string ActionLabel = "Change HRMS colour theme";
    public const string ActionDescription = "Switch the global HRMS colour theme and custom accent colour from the top bar.";

    private static readonly SemaphoreSlim SeedGate = new(1, 1);

    public static async Task<bool> CanManageAsync(
        ClaimsPrincipal? user,
        INavigationPermissionService navigation,
        HrmsDbContext db,
        CancellationToken cancellationToken = default)
    {
        if (user?.Identity?.IsAuthenticated != true) return false;

        var roleCode = user.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        if (!navigation.IsDatabaseDriven)
        {
            return AccessRightSetupPermissions.CanOpen(roleCode);
        }

        var slug = db.CompanyAuthorizationEnabled
            ? "system-parameter-global"
            : "system-parameter-setup";
        var access = await navigation.GetModuleAccessAsync(user, slug, cancellationToken);
        if (access is null) return false;
        if (access.CanDo(ActionCode)) return true;

        var actionConfigured = await db.ModuleActions.AsNoTracking()
            .AnyAsync(
                a => a.ModuleId == access.ModuleId
                    && a.ActionCode == ActionCode
                    && a.DeletedAt == null,
                cancellationToken);
        if (actionConfigured) return false;

        // Pre-migration / pre-seed fallback before theme.manage is seeded in dbo.module_actions.
        return access.CanEdit && AccessRightSetupPermissions.CanOpen(roleCode);
    }

    public static async Task EnsureActionSeededAsync(
        HrmsDbContext db,
        INavigationCacheSignal? navigationCache = null,
        CancellationToken cancellationToken = default)
    {
        await SeedGate.WaitAsync(cancellationToken);
        try
        {
            var targetModuleCode = db.CompanyAuthorizationEnabled
                ? "SYSTEM_PARAMETER_GLOBAL"
                : "SYSTEM_PARAMETER_SETUP";
            var moduleId = await db.Modules.AsNoTracking()
                .Where(m => m.ModuleCode == targetModuleCode && m.IsActive && m.DeletedAt == null)
                .Select(m => m.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (moduleId == 0) return;

            var alreadyExists = await db.ModuleActions.AsNoTracking()
                .AnyAsync(a => a.ModuleId == moduleId && a.ActionCode == ActionCode, cancellationToken);
            if (alreadyExists) return;

            var now = DateTimeOffset.UtcNow;
            var action = new ModuleAction
            {
                ModuleId = moduleId,
                ActionCode = ActionCode,
                Label = ActionLabel,
                Description = ActionDescription,
                SortOrder = 50,
                IsActive = true,
                CreatedAt = now
            };
            db.ModuleActions.Add(action);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                return;
            }

            var defaultRoleIds = await (
                from p in db.RoleModulePermissions.AsNoTracking()
                join r in db.Roles.AsNoTracking() on p.RoleId equals r.Id
                where p.ModuleId == moduleId
                    && p.CompanyId == null
                    && p.CanView
                    && r.IsActive
                    && r.DeletedAt == null
                    && AccessRightSetupPermissions.AllowedRoles.Contains(r.RoleCode)
                select r.Id)
                .Distinct()
                .ToListAsync(cancellationToken);

            if (defaultRoleIds.Count > 0)
            {
                var existingRoleIds = (await db.RoleModuleActionPermissions.AsNoTracking()
                    .Where(p => p.ModuleActionId == action.Id && p.CompanyId == null && defaultRoleIds.Contains(p.RoleId))
                    .Select(p => p.RoleId)
                    .ToListAsync(cancellationToken))
                    .ToHashSet();

                foreach (var roleId in defaultRoleIds)
                {
                    if (existingRoleIds.Contains(roleId)) continue;
                    db.RoleModuleActionPermissions.Add(new RoleModuleActionPermission
                    {
                        CompanyId = null,
                        RoleId = roleId,
                        ModuleActionId = action.Id,
                        IsAllowed = true,
                        CreatedAt = now
                    });
                }

                await db.SaveChangesAsync(cancellationToken);
            }

            navigationCache?.Invalidate();
        }
        finally
        {
            SeedGate.Release();
        }
    }
}
