using System.Data;
using System.Data.Common;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Services;

/// <summary>
/// One-time, repeatable maintenance for the ID convention documented in
/// HRMS-ID-Standardization.md. All key and foreign-key changes run in one
/// transaction and constraints are fully revalidated before commit.
/// </summary>
public static class DatabaseIdStandardizer
{
    private sealed record IdDefinition(string Table, string Prefix);
    private sealed record ForeignKeyDefinition(string Schema, string Table, string Column, string Name, string ParentTable);

    private static readonly IdDefinition[] Definitions =
    [
        new("companies", "CO"), new("branches", "BR"), new("departments", "DEP"),
        new("positions", "POS"), new("job_grades", "GR"), new("company_job_grades", "CGR"),
        new("modules", "MOD"), new("roles", "ROL"), new("role_module_permissions", "RP"),
        new("reference_types", "RT"), new("reference_values", "RV"), new("system_settings", "SYS"),
        new("users", "USR"), new("user_roles", "UR"), new("user_company_access", "UCA"),
        new("user_password_history", "UPH"), new("password_reset_tokens", "PRT"),
        new("account_lock_events", "ALE"), new("login_attempts_log", "LAL"),
        new("audit_logs", "AUD"), new("sensitive_data_access_logs", "SDA"),
        new("job_vacancies", "VAC"), new("job_applications", "APP"),
        new("applicant_personal_details", "APPD"), new("applicant_education", "EDU"),
        new("applicant_employment_history", "AEH"), new("applicant_references", "REF"),
        new("applicant_statutory_info", "ASI"), new("applicant_documents", "AD"),
        new("applicant_declarations", "DEC"), new("application_interviews", "INT"),
        new("application_interviewers", "IVW"), new("job_offers", "OFF"),
        new("onboarding_cases", "ONB"), new("onboarding_tasks", "ONBT"),
        new("employees", "EMP"), new("employee_personal_profiles", "EPP"),
        new("employee_contact_details", "ECD"), new("employee_emergency_contacts", "EC"),
        new("employee_dependents", "EDP"), new("employee_documents", "ED"),
        new("employee_bank_accounts", "BA"), new("employee_statutory_profiles", "ESP"),
        new("employee_salary_history", "ESH"), new("employee_assignment_history", "ASG"),
        new("employee_company_transfer_history", "ECT"), new("employee_change_history", "ECH"),
        new("employee_exits", "EXT"), new("appraisal_cycles", "AC"),
        new("appraisal_forms", "AF"), new("appraisal_form_versions", "AFV"),
        new("appraisal_form_criteria", "AFC"), new("appraisals", "APR"),
        new("appraisal_scores", "ASC"), new("appraisal_status_history", "ASH"),
        new("appraisal_hr_actions", "AHA")
    ];

    public static async Task StandardizeAsync(HrmsDbContext db, CancellationToken cancellationToken = default)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            await ExecuteAsync(connection, transaction, "SET XACT_ABORT ON;", cancellationToken);
            var existing = await GetExistingDefinitionsAsync(connection, transaction, cancellationToken);
            var foreignKeys = await GetForeignKeysAsync(connection, transaction, existing, cancellationToken);

            Console.WriteLine($"Found {existing.Count} standardized HRMS tables and {foreignKeys.Count} related foreign keys.");

            await EnsureMissingEmployeeRecordsAsync(connection, transaction, cancellationToken);
            await CreateMappingsAsync(connection, transaction, existing, cancellationToken);
            await SetForeignKeysEnabledAsync(connection, transaction, foreignKeys, enabled: false, cancellationToken);
            await UpdateForeignKeyValuesAsync(connection, transaction, foreignKeys, cancellationToken);
            await UpdateAuditUserReferencesAsync(connection, transaction, cancellationToken);
            await UpdatePrimaryKeysAsync(connection, transaction, existing, cancellationToken);
            await StandardizeEmployeeNumbersAsync(connection, transaction, cancellationToken);
            await SetForeignKeysEnabledAsync(connection, transaction, foreignKeys, enabled: true, cancellationToken);
            await RestartSequencesAsync(connection, transaction, existing, cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            await PrintSummaryAsync(connection, cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static async Task<List<IdDefinition>> GetExistingDefinitionsAsync(
        DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var result = new List<IdDefinition>();
        foreach (var definition in Definitions)
        {
            var count = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo') AND name = @table;",
                cancellationToken, ("@table", definition.Table)));
            if (count == 1) result.Add(definition);
        }
        return result;
    }

    private static async Task<List<ForeignKeyDefinition>> GetForeignKeysAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyCollection<IdDefinition> definitions,
        CancellationToken cancellationToken)
    {
        var targetTables = definitions.Select(x => x.Table).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<ForeignKeyDefinition>();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT OBJECT_SCHEMA_NAME(fk.parent_object_id), OBJECT_NAME(fk.parent_object_id),
                   child_column.name, fk.name, OBJECT_NAME(fk.referenced_object_id)
            FROM sys.foreign_keys fk
            INNER JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
            INNER JOIN sys.columns child_column
                ON child_column.object_id = fkc.parent_object_id
               AND child_column.column_id = fkc.parent_column_id
            INNER JOIN sys.columns parent_column
                ON parent_column.object_id = fkc.referenced_object_id
               AND parent_column.column_id = fkc.referenced_column_id
            WHERE OBJECT_SCHEMA_NAME(fk.referenced_object_id) = N'dbo'
              AND parent_column.name = N'id';
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var parentTable = reader.GetString(4);
            if (targetTables.Contains(parentTable))
            {
                result.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), parentTable));
            }
        }
        return result;
    }

    private static async Task EnsureMissingEmployeeRecordsAsync(
        DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        const string sql = """
            IF EXISTS (SELECT 1 FROM dbo.users WHERE employee_id IS NULL AND is_active = 1 AND deleted_at IS NULL)
            BEGIN
                DECLARE @company_id varchar(40) =
                    (SELECT TOP (1) id FROM dbo.companies WHERE is_active = 1 AND deleted_at IS NULL ORDER BY created_at, id);
                IF @company_id IS NULL THROW 51000, 'Cannot create employee profiles because no active company exists.', 1;
                DECLARE @template_employee_id varchar(40) =
                    (SELECT TOP (1) id FROM dbo.employees WHERE company_id = @company_id AND is_active = 1 AND deleted_at IS NULL ORDER BY created_at, id);
                IF @template_employee_id IS NULL THROW 51001, 'Cannot create employee profiles because the active company has no employee assignment template.', 1;

                CREATE TABLE #NewEmployees
                (
                    user_id varchar(40) NOT NULL PRIMARY KEY,
                    employee_id varchar(40) NOT NULL,
                    employee_no varchar(50) NOT NULL,
                    full_name nvarchar(200) NOT NULL,
                    created_at datetimeoffset NOT NULL
                );

                INSERT #NewEmployees (user_id, employee_id, employee_no, full_name, created_at)
                SELECT u.id,
                       CONCAT('~NEWEMP', ROW_NUMBER() OVER (ORDER BY u.created_at, u.id)),
                       CONCAT('~NEWNO', ROW_NUMBER() OVER (ORDER BY u.created_at, u.id)),
                       COALESCE(role_name.role_name,
                           REPLACE(LEFT(u.email, CHARINDEX('@', u.email + '@') - 1), '.', ' ')),
                       COALESCE(u.created_at, SYSUTCDATETIME())
                FROM dbo.users u
                OUTER APPLY
                (
                    SELECT TOP (1) r.role_name
                    FROM dbo.user_roles ur
                    INNER JOIN dbo.roles r ON r.id = ur.role_id
                    WHERE ur.user_id = u.id
                    ORDER BY ur.is_primary DESC, r.role_name
                ) role_name
                WHERE u.employee_id IS NULL AND u.is_active = 1 AND u.deleted_at IS NULL;

                INSERT dbo.employees
                    (id, company_id, employee_no, full_name, preferred_name, date_of_joining,
                     employment_type_id, status_id, position_id, department_id, job_grade_id,
                     superior_id, branch_id, is_active, created_at, updated_at)
                SELECT n.employee_id, @company_id, n.employee_no, n.full_name, n.full_name,
                       CONVERT(date, n.created_at), template.employment_type_id, template.status_id,
                       template.position_id, template.department_id, template.job_grade_id,
                       template.id, template.branch_id, 1, n.created_at, SYSUTCDATETIME()
                FROM #NewEmployees n
                CROSS JOIN dbo.employees template
                WHERE template.id = @template_employee_id;

                UPDATE u SET employee_id = n.employee_id, updated_at = SYSUTCDATETIME()
                FROM dbo.users u
                INNER JOIN #NewEmployees n ON n.user_id = u.id;
            END;
            """;
        await ExecuteAsync(connection, transaction, sql, cancellationToken);
    }

    private static async Task CreateMappingsAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyCollection<IdDefinition> definitions,
        CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, transaction, """
            CREATE TABLE #IdMap
            (
                table_name sysname NOT NULL,
                old_id varchar(40) NOT NULL,
                temp_id varchar(40) NOT NULL,
                new_id varchar(40) NOT NULL,
                CONSTRAINT PK_IdMap PRIMARY KEY (table_name, old_id)
            );
            """, cancellationToken);

        foreach (var definition in definitions)
        {
            var table = Quote(definition.Table);
            var hasCreatedAt = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(@object) AND name = N'created_at';",
                cancellationToken, ("@object", $"dbo.{definition.Table}"))) == 1;
            var order = hasCreatedAt
                ? "created_at, id"
                : "COALESCE(TRY_CONVERT(bigint, SUBSTRING(id, CHARINDEX('-', id) + 1, 40)), 9223372036854775807), id";
            var sql = $"""
                ;WITH ordered AS
                (
                    SELECT id, ROW_NUMBER() OVER (ORDER BY {order}) AS sequence_no
                    FROM dbo.{table}
                )
                INSERT #IdMap (table_name, old_id, temp_id, new_id)
                SELECT @table, id, CONCAT('~TMP', sequence_no), CONCAT(@prefix, '-', sequence_no)
                FROM ordered;
                """;
            await ExecuteAsync(connection, transaction, sql, cancellationToken,
                ("@table", definition.Table), ("@prefix", definition.Prefix));
        }
    }

    private static async Task SetForeignKeysEnabledAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyCollection<ForeignKeyDefinition> foreignKeys,
        bool enabled,
        CancellationToken cancellationToken)
    {
        foreach (var fk in foreignKeys.DistinctBy(x => (x.Schema, x.Table, x.Name)))
        {
            var action = enabled ? "WITH CHECK CHECK" : "NOCHECK";
            await ExecuteAsync(connection, transaction,
                $"ALTER TABLE {Quote(fk.Schema)}.{Quote(fk.Table)} {action} CONSTRAINT {Quote(fk.Name)};",
                cancellationToken);
        }
    }

    private static async Task UpdateForeignKeyValuesAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyCollection<ForeignKeyDefinition> foreignKeys,
        CancellationToken cancellationToken)
    {
        foreach (var fk in foreignKeys)
        {
            var sql = $"""
                UPDATE child SET {Quote(fk.Column)} = map.new_id
                FROM {Quote(fk.Schema)}.{Quote(fk.Table)} child
                INNER JOIN #IdMap map
                    ON map.table_name = @parent_table
                   AND map.old_id = child.{Quote(fk.Column)};
                """;
            await ExecuteAsync(connection, transaction, sql, cancellationToken, ("@parent_table", fk.ParentTable));
        }
    }

    private static async Task UpdateAuditUserReferencesAsync(
        DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        var columns = new List<(string Schema, string Table, string Column)>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT OBJECT_SCHEMA_NAME(c.object_id), OBJECT_NAME(c.object_id), c.name
                FROM sys.columns c
                INNER JOIN sys.tables t ON t.object_id = c.object_id
                WHERE c.name IN (N'created_by', N'updated_by')
                  AND TYPE_NAME(c.user_type_id) IN (N'varchar', N'nvarchar');
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                columns.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        foreach (var column in columns)
        {
            var sql = $"""
                UPDATE child SET {Quote(column.Column)} = map.new_id
                FROM {Quote(column.Schema)}.{Quote(column.Table)} child
                INNER JOIN #IdMap map
                    ON map.table_name = N'users'
                   AND map.old_id = child.{Quote(column.Column)};
                """;
            await ExecuteAsync(connection, transaction, sql, cancellationToken);
        }
    }

    private static async Task UpdatePrimaryKeysAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyCollection<IdDefinition> definitions,
        CancellationToken cancellationToken)
    {
        foreach (var definition in definitions)
        {
            var table = Quote(definition.Table);
            await ExecuteAsync(connection, transaction, $"""
                UPDATE target SET id = map.temp_id
                FROM dbo.{table} target
                INNER JOIN #IdMap map ON map.table_name = @table AND map.old_id = target.id;

                UPDATE target SET id = map.new_id
                FROM dbo.{table} target
                INNER JOIN #IdMap map ON map.table_name = @table AND map.temp_id = target.id;
                """, cancellationToken, ("@table", definition.Table));
        }
    }

    private static async Task StandardizeEmployeeNumbersAsync(
        DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE dbo.employees
            SET employee_no = CONCAT('~NO', REPLACE(id, '-', ''));

            ;WITH numbered AS
            (
                SELECT e.employee_no,
                       CONCAT(c.company_code, ROW_NUMBER() OVER
                           (PARTITION BY e.company_id ORDER BY e.created_at, e.id)) AS new_employee_no
                FROM dbo.employees e
                INNER JOIN dbo.companies c ON c.id = e.company_id
            )
            UPDATE numbered SET employee_no = new_employee_no;
            """;
        await ExecuteAsync(connection, transaction, sql, cancellationToken);
    }

    private static async Task RestartSequencesAsync(
        DbConnection connection,
        DbTransaction transaction,
        IReadOnlyCollection<IdDefinition> definitions,
        CancellationToken cancellationToken)
    {
        foreach (var definition in definitions)
        {
            var sequence = $"seq_{definition.Table}";
            var rowCount = Convert.ToInt64(await ScalarAsync(connection, transaction,
                $"SELECT COUNT_BIG(*) FROM dbo.{Quote(definition.Table)};", cancellationToken));
            var restartWith = rowCount + 1;
            var sequenceExists = Convert.ToInt32(await ScalarAsync(connection, transaction,
                "SELECT COUNT(*) FROM sys.sequences WHERE schema_id = SCHEMA_ID(N'dbo') AND name = @name;",
                cancellationToken, ("@name", sequence))) == 1;
            if (sequenceExists)
            {
                await ExecuteAsync(connection, transaction,
                    $"ALTER SEQUENCE dbo.{Quote(sequence)} RESTART WITH {restartWith} INCREMENT BY 1;",
                    cancellationToken);
            }
        }
    }

    private static async Task PrintSummaryAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        Console.WriteLine("HRMS IDs standardized and all foreign keys revalidated.");
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT u.id, u.employee_id, u.email, r.role_name
            FROM dbo.users u
            LEFT JOIN dbo.user_roles ur ON ur.user_id = u.id AND ur.is_primary = 1
            LEFT JOIN dbo.roles r ON r.id = ur.role_id
            ORDER BY u.created_at, u.id;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            Console.WriteLine($"  {reader.GetString(0),-8} {Convert.ToString(reader.GetValue(1)),-8} {reader.GetString(2),-36} {reader.GetValue(3)}");
        }
    }

    private static async Task ExecuteAsync(
        DbConnection connection,
        DbTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 180;
        AddParameters(command, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object> ScalarAsync(
        DbConnection connection,
        DbTransaction transaction,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object? Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        AddParameters(command, parameters);
        return await command.ExecuteScalarAsync(cancellationToken) ?? 0;
    }

    private static void AddParameters(DbCommand command, IEnumerable<(string Name, object? Value)> parameters)
    {
        foreach (var parameter in parameters)
        {
            var dbParameter = command.CreateParameter();
            dbParameter.ParameterName = parameter.Name;
            dbParameter.Value = parameter.Value ?? DBNull.Value;
            command.Parameters.Add(dbParameter);
        }
    }

    private static string Quote(string identifier) => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
}
