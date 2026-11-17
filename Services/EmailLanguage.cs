using System.Data;
using System.Data.Common;
using HrmsLogin.Data;
using HrmsLogin.Services.Localization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Services;

/// <summary>
/// Chooses the language of an e-mail from its recipient (dbo.user_preferences, Database/189).
/// Same lookups as <see cref="UserLanguagePreferenceService"/>, but safe to call inside the
/// caller's EF transaction (outbox writes are usually queued inside one) and never throws:
/// any failure, a missing table or a non-relational provider simply means English.
/// </summary>
public static class EmailLanguage
{
    /// <summary>Normalized culture for a template/renderer call: null means English (the default wording).</summary>
    public static string? NonDefault(string? culture) =>
        AppCultures.Normalize(culture) is { } c && c != AppCultures.English ? c : null;

    public static async Task<string?> ForUserAsync(HrmsDbContext db, long? userId, CancellationToken ct = default)
    {
        if (userId is not long id) return null;
        var map = await ForUsersAsync(db, [id], ct);
        return map.TryGetValue(id, out var culture) ? culture : null;
    }

    public static async Task<IReadOnlyDictionary<long, string>> ForUsersAsync(HrmsDbContext db, IEnumerable<long> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToArray();
        var result = new Dictionary<long, string>();
        if (ids.Length == 0) return result;
        await ReadAsync(db, """
            IF OBJECT_ID(N'dbo.user_preferences', N'U') IS NOT NULL
                SELECT p.user_id, p.preferred_language
                FROM dbo.user_preferences p
                WHERE p.user_id IN (SELECT CAST(value AS bigint) FROM STRING_SPLIT(@ids, ','))
                  AND p.preferred_language IS NOT NULL;
            """, [new SqlParameter("@ids", string.Join(',', ids))], reader =>
        {
            if (AppCultures.Normalize(reader.GetString(1)) is { } culture) result[reader.GetInt64(0)] = culture;
        }, ct);
        return result;
    }

    public static async Task<string?> ForEmailAsync(HrmsDbContext db, string? email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        string? found = null;
        await ReadAsync(db, """
            IF OBJECT_ID(N'dbo.user_preferences', N'U') IS NOT NULL
                SELECT TOP (1) p.preferred_language
                FROM dbo.user_preferences p
                JOIN dbo.users u ON u.id = p.user_id
                WHERE u.email = @email AND u.deleted_at IS NULL AND p.preferred_language IS NOT NULL
                ORDER BY u.is_active DESC, u.id DESC;
            """, [new SqlParameter("@email", email.Trim())], reader => found ??= AppCultures.Normalize(reader.GetString(0)), ct);
        return found;
    }

    /// <summary>The user's own preference first, otherwise the preference of the account that owns the address.</summary>
    public static async Task<string?> ResolveAsync(HrmsDbContext db, long? userId, string? email, CancellationToken ct = default) =>
        await ForUserAsync(db, userId, ct) ?? await ForEmailAsync(db, email, ct);

    /// <summary>Runs a read on the context's connection, enlisted in its current transaction. Errors are swallowed.</summary>
    internal static async Task ReadAsync(HrmsDbContext db, string sql, IReadOnlyList<SqlParameter> parameters, Action<DbDataReader> row, CancellationToken ct)
    {
        DbConnection connection;
        try
        {
            if (!db.Database.IsRelational()) return;
            connection = db.Database.GetDbConnection();
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return; }
        var openedHere = connection.State != ConnectionState.Open;
        try
        {
            if (openedHere) await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            foreach (var parameter in parameters) command.Parameters.Add(new SqlParameter(parameter.ParameterName, parameter.Value));
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) row(reader);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Language is a nicety: an unavailable table or connection problem must never block delivery.
        }
        finally
        {
            if (openedHere && connection.State == ConnectionState.Open) await connection.CloseAsync();
        }
    }
}
