using System.Text.Json;
using Microsoft.Data.SqlClient;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: SchemaAudit <appsettings.json>");
    return 2;
}

using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(args[0]));
var connectionString = settings.RootElement
    .GetProperty("ConnectionStrings")
    .GetProperty("HRMS")
    .GetString() ?? throw new InvalidOperationException("Missing HRMS connection string.");

await using var connection = new SqlConnection(connectionString);
await connection.OpenAsync();

static async Task PrintAsync(SqlConnection connection, string title, string sql)
{
    Console.WriteLine($"\n=== {title} ===");
    await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
    await using var reader = await command.ExecuteReaderAsync();
    for (var i = 0; i < reader.FieldCount; i++)
    {
        if (i > 0) Console.Write('\t');
        Console.Write(reader.GetName(i));
    }
    Console.WriteLine();
    while (await reader.ReadAsync())
    {
        for (var i = 0; i < reader.FieldCount; i++)
        {
            if (i > 0) Console.Write('\t');
            Console.Write(reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i))?.Replace('\t', ' '));
        }
        Console.WriteLine();
    }
}

await PrintAsync(connection, "SERVER", "SELECT @@SERVERNAME AS server_name, DB_NAME() AS database_name, @@VERSION AS version;");

await PrintAsync(connection, "TABLES", """
    SELECT s.name AS schema_name, t.name AS table_name,
           SUM(CASE WHEN p.index_id IN (0,1) THEN p.rows ELSE 0 END) AS row_count
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id=t.schema_id
    LEFT JOIN sys.partitions p ON p.object_id=t.object_id
    GROUP BY s.name,t.name
    ORDER BY s.name,t.name;
    """);

await PrintAsync(connection, "ID_COLUMNS", """
    SELECT s.name AS schema_name, t.name AS table_name, c.column_id, c.name AS column_name,
           ty.name AS data_type, c.max_length, c.is_nullable, c.is_identity,
           dc.definition AS default_definition,
           CASE WHEN pk.column_id IS NULL THEN 0 ELSE 1 END AS is_primary_key,
           CASE WHEN fkp.parent_column_id IS NULL THEN 0 ELSE 1 END AS is_foreign_key,
           OBJECT_SCHEMA_NAME(fkp.referenced_object_id) AS referenced_schema,
           OBJECT_NAME(fkp.referenced_object_id) AS referenced_table,
           COL_NAME(fkp.referenced_object_id,fkp.referenced_column_id) AS referenced_column
    FROM sys.columns c
    JOIN sys.tables t ON t.object_id=c.object_id
    JOIN sys.schemas s ON s.schema_id=t.schema_id
    JOIN sys.types ty ON ty.user_type_id=c.user_type_id
    LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
    LEFT JOIN (
      SELECT ic.object_id,ic.column_id
      FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
      WHERE i.is_primary_key=1
    ) pk ON pk.object_id=c.object_id AND pk.column_id=c.column_id
    LEFT JOIN sys.foreign_key_columns fkp ON fkp.parent_object_id=c.object_id AND fkp.parent_column_id=c.column_id
    WHERE c.name='id' OR c.name LIKE '%[_]id' OR c.name IN ('created_by','updated_by')
    ORDER BY s.name,t.name,c.column_id;
    """);

await PrintAsync(connection, "BUSINESS_CODES", """
    SELECT s.name AS schema_name,t.name AS table_name,c.name AS column_name,ty.name AS data_type,
           c.max_length,c.is_nullable,dc.definition AS default_definition
    FROM sys.columns c
    JOIN sys.tables t ON t.object_id=c.object_id
    JOIN sys.schemas s ON s.schema_id=t.schema_id
    JOIN sys.types ty ON ty.user_type_id=c.user_type_id
    LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
    WHERE c.name IN ('employee_no','application_no','offer_no','onboarding_no','vacancy_code')
    ORDER BY s.name,t.name,c.column_id;
    """);

await PrintAsync(connection, "SEQUENCES", """
    SELECT SCHEMA_NAME(schema_id) AS schema_name,name,type_desc,start_value,increment,current_value
    FROM sys.sequences ORDER BY schema_name,name;
    """);

await PrintAsync(connection, "FOREIGN_KEYS", """
    SELECT OBJECT_SCHEMA_NAME(fk.parent_object_id) AS child_schema,
           OBJECT_NAME(fk.parent_object_id) AS child_table,
           cc.name AS child_column,fk.name AS constraint_name,
           OBJECT_SCHEMA_NAME(fk.referenced_object_id) AS parent_schema,
           OBJECT_NAME(fk.referenced_object_id) AS parent_table,
           pc.name AS parent_column,fk.delete_referential_action_desc
    FROM sys.foreign_keys fk
    JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id=fk.object_id
    JOIN sys.columns cc ON cc.object_id=fkc.parent_object_id AND cc.column_id=fkc.parent_column_id
    JOIN sys.columns pc ON pc.object_id=fkc.referenced_object_id AND pc.column_id=fkc.referenced_column_id
    ORDER BY child_schema,child_table,constraint_name,fkc.constraint_column_id;
    """);

return 0;
