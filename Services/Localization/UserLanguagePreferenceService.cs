using System.Data;
using HrmsLogin.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Services.Localization;

/// <summary>
/// Stores each user's interface language in dbo.user_preferences (Database/189_UserLanguagePreference.sql).
/// Lookups never block sign-in or e-mail delivery: if the table has not been installed yet the
/// preference is simply treated as not set.
/// </summary>
public sealed class UserLanguagePreferenceService(HrmsDbContext db, ILogger<UserLanguagePreferenceService> logger)
{
    public async Task<string?> GetAsync(long userId, CancellationToken cancellationToken = default)
    {
        var map = await GetManyAsync([userId], cancellationToken);
        return map.TryGetValue(userId, out var culture) ? culture : null;
    }

    /// <summary>Preferred language per user id (users without one are omitted).</summary>
    public async Task<IReadOnlyDictionary<long, string>> GetManyAsync(IEnumerable<long> userIds, CancellationToken cancellationToken = default)
    {
        var ids = userIds.Distinct().ToArray();
        var result = new Dictionary<long, string>();
        if (ids.Length == 0) return result;

        await WithConnectionAsync(async connection =>
        {
            await using var command = CreateCommand(connection);
            command.CommandText = """
                IF OBJECT_ID(N'dbo.user_preferences', N'U') IS NOT NULL
                    SELECT p.user_id, p.preferred_language
                    FROM dbo.user_preferences p
                    WHERE p.user_id IN (SELECT CAST(value AS bigint) FROM STRING_SPLIT(@ids, ','))
                      AND p.preferred_language IS NOT NULL;
                """;
            command.Parameters.Add(new SqlParameter("@ids", string.Join(',', ids)));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (AppCultures.Normalize(reader.GetString(1)) is { } culture)
                    result[reader.GetInt64(0)] = culture;
            }
        }, cancellationToken);
        return result;
    }

    /// <summary>Preferred language for a user identified by e-mail address (case-insensitive), or null.</summary>
    public async Task<string?> GetByEmailAsync(string? email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        string? found = null;
        await WithConnectionAsync(async connection =>
        {
            await using var command = CreateCommand(connection);
            command.CommandText = """
                IF OBJECT_ID(N'dbo.user_preferences', N'U') IS NOT NULL
                    SELECT TOP (1) p.preferred_language
                    FROM dbo.user_preferences p
                    JOIN dbo.users u ON u.id = p.user_id
                    WHERE u.email = @email AND p.preferred_language IS NOT NULL;
                """;
            command.Parameters.Add(new SqlParameter("@email", email.Trim()));
            found = AppCultures.Normalize(await command.ExecuteScalarAsync(cancellationToken) as string);
        }, cancellationToken);
        return found;
    }

    public async Task<bool> SetAsync(long userId, string culture, CancellationToken cancellationToken = default)
    {
        var normalized = AppCultures.Normalize(culture) ?? throw new ArgumentException("Unsupported language.", nameof(culture));
        var saved = false;
        await WithConnectionAsync(async connection =>
        {
            await using var command = CreateCommand(connection);
            command.CommandText = """
                IF OBJECT_ID(N'dbo.user_preferences', N'U') IS NOT NULL
                BEGIN
                    UPDATE dbo.user_preferences
                       SET preferred_language = @lang, updated_at = SYSDATETIMEOFFSET()
                     WHERE user_id = @userId;
                    IF @@ROWCOUNT = 0
                        INSERT dbo.user_preferences(user_id, preferred_language, updated_at)
                        VALUES (@userId, @lang, SYSDATETIMEOFFSET());
                    SELECT CAST(1 AS bit);
                END
                ELSE SELECT CAST(0 AS bit);
                """;
            command.Parameters.Add(new SqlParameter("@userId", userId));
            command.Parameters.Add(new SqlParameter("@lang", SqlDbType.VarChar, 10) { Value = normalized });
            saved = await command.ExecuteScalarAsync(cancellationToken) is true;
        }, cancellationToken);
        return saved;
    }

    // Joins the caller's EF transaction, if any; SqlClient rejects commands without it.
    private System.Data.Common.DbCommand CreateCommand(System.Data.Common.DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        return command;
    }

    private async Task WithConnectionAsync(Func<System.Data.Common.DbConnection, Task> work, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        try
        {
            if (openedHere) await connection.OpenAsync(cancellationToken);
            await work(connection);
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            logger.LogWarning(ex, "User language preference could not be read or saved.");
        }
        finally
        {
            if (openedHere && connection.State == ConnectionState.Open) await connection.CloseAsync();
        }
    }
}
