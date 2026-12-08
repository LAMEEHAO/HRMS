using System.Data;
using System.Data.Common;
using System.Security.Claims;
using HrmsLogin.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public sealed record AppearanceState(string Mode, string CompanyDefault, bool HasPersonalChoice, bool CanChange)
{
    public const string Light = "light";
    public const string Company = "company";
    public static readonly IReadOnlyList<string> Modes = [Light, "dark", "system"];

    public static bool IsMode(string? value) => value is not null && Modes.Contains(value);
}

public sealed class AppearanceService(HrmsDbContext db, ICompanyTimeService companyTime, ILogger<AppearanceService> logger)
{
    public const string ChangeAction = "appearance.change";

    public async Task<AppearanceState> GetAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (user.GetCompanyId() is not { } companyId || !TryGetUserId(user, out var userId))
            return new(AppearanceState.Light, AppearanceState.Light, false, false);

        var canChange = false;
        try
        {
            canChange = await CanChangeAsync(userId, companyId, ct);
        }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "The company appearance permission could not be resolved.");
        }
        var companyDefault = AppearanceState.Light;
        string? personalMode = null;

        await WithConnectionAsync(async connection =>
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                IF OBJECT_ID(N'dbo.appearance_preferences', N'U') IS NOT NULL
                    SELECT user_id, appearance
                    FROM dbo.appearance_preferences
                    WHERE company_id = @companyId AND (user_id IS NULL OR user_id = @userId);
                """;
            BindScope(command, companyId, canChange ? userId : null);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var mode = reader.GetString(1);
                if (!AppearanceState.IsMode(mode)) continue;
                if (reader.IsDBNull(0)) companyDefault = mode;
                else personalMode = mode;
            }
            return true;
        }, ct);

        return new(personalMode ?? companyDefault, companyDefault, personalMode is not null, canChange);
    }

    public async Task<bool> CanChangeAsync(long userId, long companyId, CancellationToken ct)
    {
        var today = await companyTime.GetTodayForCompanyAsync(companyId, ct);
        var memberships = db.UserRoles.AsNoTracking();
        if (db.CompanyAuthorizationEnabled)
            memberships = memberships.Where(member => member.CompanyId == companyId);

        // Appearance is opt-in even for system accounts. A platform role or a grant
        // in a different company never confers this personal setting.
        return await (
            from member in memberships
            join right in db.RoleModulePermissions.AsNoTracking() on member.RoleId equals right.RoleId
            join grant in db.RoleModuleActionPermissions.AsNoTracking() on member.RoleId equals grant.RoleId
            join action in db.ModuleActions.AsNoTracking() on grant.ModuleActionId equals action.Id
            join module in db.Modules.AsNoTracking() on action.ModuleId equals module.Id
            where member.UserId == userId && member.User.IsActive && member.User.DeletedAt == null
                && member.User.LockedAt == null && member.Role.IsActive && member.Role.DeletedAt == null
                && member.ValidFrom <= today && (member.ValidUntil == null || member.ValidUntil >= today)
                && right.CompanyId == companyId && right.CanView && right.ModuleId == action.ModuleId
                && grant.CompanyId == companyId && grant.IsAllowed && action.ActionCode == ChangeAction
                && action.IsActive && action.DeletedAt == null && module.ModuleCode == "MY_PROFILE"
                && module.WorkspaceScope == "COMPANY" && module.IsActive && module.DeletedAt == null
            select grant.Id
        ).AnyAsync(ct);
    }

    public async Task<bool> CanChangeCompanyDefaultAsync(long userId, long companyId, CancellationToken ct)
    {
        var today = await companyTime.GetTodayForCompanyAsync(db.CompanyAuthorizationEnabled ? null : companyId, ct);
        const string developer = "SYSTEM_DEVELOPER";
        if (db.CompanyAuthorizationEnabled)
        {
            return await db.PlatformUserRoles.AsNoTracking().AnyAsync(member =>
                member.UserId == userId && member.User.IsActive && member.User.DeletedAt == null
                && member.User.LockedAt == null && member.Role.IsActive && member.Role.DeletedAt == null
                && member.Role.RoleCode == developer
                && member.ValidFrom <= today && (member.ValidUntil == null || member.ValidUntil >= today), ct);
        }

        return await db.UserRoles.AsNoTracking().AnyAsync(member =>
            member.UserId == userId && member.User.IsActive && member.User.DeletedAt == null
            && member.User.LockedAt == null && member.Role.IsActive && member.Role.DeletedAt == null
            && member.Role.RoleCode == developer
            && member.ValidFrom <= today && (member.ValidUntil == null || member.ValidUntil >= today), ct);
    }

    public Task<bool?> SaveAsync(long companyId, long? userId, string mode, CancellationToken ct) =>
        WithConnectionAsync(async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                IF OBJECT_ID(N'dbo.appearance_preferences', N'U') IS NULL
                    SELECT CAST(NULL AS bit);
                ELSE
                BEGIN
                    IF @appearance = 'company'
                        DELETE FROM dbo.appearance_preferences
                        WHERE company_id = @companyId AND user_id = @userId;
                    ELSE
                    BEGIN
                        UPDATE dbo.appearance_preferences WITH (UPDLOCK)
                        SET appearance = @appearance, updated_at = SYSDATETIMEOFFSET()
                        WHERE company_id = @companyId
                          AND (user_id = @userId OR (user_id IS NULL AND @userId IS NULL));

                        IF @@ROWCOUNT = 0
                            INSERT dbo.appearance_preferences (company_id, user_id, appearance)
                            VALUES (@companyId, @userId, @appearance);
                    END;
                    SELECT CAST(1 AS bit);
                END;
                """;
            BindScope(command, companyId, userId);
            command.Parameters.Add(new SqlParameter("@appearance", SqlDbType.VarChar, 8) { Value = mode });
            var saved = (await command.ExecuteScalarAsync(ct)) as bool?;
            await transaction.CommitAsync(ct);
            return saved;
        }, ct);

    public static bool TryGetUserId(ClaimsPrincipal user, out long userId) =>
        long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out userId);

    private static void BindScope(DbCommand command, long companyId, long? userId)
    {
        command.Parameters.Add(new SqlParameter("@companyId", SqlDbType.BigInt) { Value = companyId });
        command.Parameters.Add(new SqlParameter("@userId", SqlDbType.BigInt) { Value = (object?)userId ?? DBNull.Value });
    }

    private async Task<bool?> WithConnectionAsync(Func<DbConnection, Task<bool?>> action, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        try
        {
            if (openedHere) await connection.OpenAsync(ct);
            return await action(connection);
        }
        catch (SqlException ex)
        {
            logger.LogWarning(ex, "Appearance preferences could not be read or saved.");
            return false;
        }
        finally
        {
            if (openedHere && connection.State == ConnectionState.Open) await connection.CloseAsync();
        }
    }
}
