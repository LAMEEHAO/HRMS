using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Management.Common;
using Microsoft.SqlServer.Management.Smo;

if (args.Length is < 3 or > 4)
{
    Console.Error.WriteLine("Usage: SchemaExporter <appsettings.json> <database> <schema.sql> [seed.sql]");
    return 2;
}

using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(args[0]));
var sourceConnection = settings.RootElement.GetProperty("ConnectionStrings").GetProperty("HRMS").GetString()
    ?? throw new InvalidOperationException("Missing HRMS connection string.");
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(sourceConnection)
{
    InitialCatalog = args[1]
};

using var sqlConnection = new Microsoft.Data.SqlClient.SqlConnection(builder.ConnectionString);
var serverConnection = new ServerConnection(sqlConnection);
var server = new Server(serverConnection);
var database = server.Databases[args[1]] ?? throw new InvalidOperationException("Database was not found.");

var options = new ScriptingOptions
{
    ScriptSchema = true,
    ScriptData = false,
    SchemaQualify = true,
    DriAll = true,
    Indexes = true,
    Triggers = true,
    IncludeIfNotExists = true,
    IncludeHeaders = false,
    ScriptBatchTerminator = true,
    NoCollation = true,
    WithDependencies = true,
    Permissions = false,
    ExtendedProperties = false
};

var urns = database.Tables.Cast<Table>()
    .Where(table => !table.IsSystemObject && table.Schema == "dbo")
    .Select(table => table.Urn)
    .Concat(database.Sequences.Cast<Sequence>()
        .Where(sequence => sequence.Schema == "dbo")
        .Select(sequence => sequence.Urn))
    .Concat(database.StoredProcedures.Cast<StoredProcedure>()
        .Where(procedure => !procedure.IsSystemObject && procedure.Schema == "dbo")
        .Select(procedure => procedure.Urn))
    .ToArray();

var scripter = new Scripter(server) { Options = options };
await using var writer = new StreamWriter(args[2], false, new UTF8Encoding(false));
await writer.WriteLineAsync("/* HQ HRMS baseline schema generated from the bigint rehearsal database. */");
await writer.WriteLineAsync("SET ANSI_NULLS ON;");
await writer.WriteLineAsync("SET QUOTED_IDENTIFIER ON;");
await writer.WriteLineAsync("SET XACT_ABORT ON;");
await writer.WriteLineAsync("GO");
foreach (var statement in scripter.Script(urns).Cast<string>())
{
    await writer.WriteLineAsync(NormalizeDefaultConstraintGuard(statement.TrimEnd()));
    await writer.WriteLineAsync("GO");
}

Console.WriteLine($"Wrote schema for {database.Tables.Cast<Table>().Count(table => !table.IsSystemObject)} tables to {args[2]}.");

if (args.Length == 4)
{
    await using var seedWriter = new StreamWriter(args[3], false, new UTF8Encoding(false));
    await seedWriter.WriteLineAsync("/* HQ HRMS development seed generated from the bigint rehearsal database. */");
    await seedWriter.WriteLineAsync("SET NOCOUNT ON;");
    await seedWriter.WriteLineAsync("SET XACT_ABORT ON;");
    await seedWriter.WriteLineAsync("SET ANSI_NULLS ON;");
    await seedWriter.WriteLineAsync("SET QUOTED_IDENTIFIER ON;");
    await seedWriter.WriteLineAsync("GO");
    await seedWriter.WriteLineAsync("IF NOT EXISTS (SELECT 1 FROM dbo.companies) AND NOT EXISTS (SELECT 1 FROM dbo.users)");
    await seedWriter.WriteLineAsync("BEGIN");
    await seedWriter.WriteLineAsync("    EXEC sys.sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';");

    await using var dataConnection = new SqlConnection(builder.ConnectionString);
    await dataConnection.OpenAsync();
    var populatedTables = new List<string>();
    await using (var tableCommand = new SqlCommand("""
        SELECT t.name
        FROM sys.tables t
        WHERE SCHEMA_NAME(t.schema_id) = N'dbo'
          AND EXISTS (SELECT 1 FROM sys.partitions p WHERE p.object_id=t.object_id AND p.index_id IN (0,1) AND p.rows>0)
        ORDER BY t.name;
        """, dataConnection))
    {
        await using var tableReader = await tableCommand.ExecuteReaderAsync();
        while (await tableReader.ReadAsync()) populatedTables.Add(tableReader.GetString(0));
    }

    foreach (var tableName in populatedTables)
    {
        var columns = new List<string>();
        await using (var columnCommand = new SqlCommand("""
            SELECT c.name
            FROM sys.columns c
            WHERE c.object_id=OBJECT_ID(N'dbo.' + @table)
              AND c.is_computed=0
              AND TYPE_NAME(c.system_type_id) NOT IN (N'timestamp',N'rowversion')
            ORDER BY c.column_id;
            """, dataConnection))
        {
            columnCommand.Parameters.AddWithValue("@table", tableName);
            await using var columnReader = await columnCommand.ExecuteReaderAsync();
            while (await columnReader.ReadAsync()) columns.Add(columnReader.GetString(0));
        }

        if (columns.Count == 0) continue;
        var quotedColumns = string.Join(", ", columns.Select(column => $"[{column.Replace("]", "]]", StringComparison.Ordinal)}]"));
        var quotedTable = $"[dbo].[{tableName.Replace("]", "]]", StringComparison.Ordinal)}]";
        await using var rowCommand = new SqlCommand($"SELECT {quotedColumns} FROM {quotedTable};", dataConnection);
        await using var rowReader = await rowCommand.ExecuteReaderAsync();
        while (await rowReader.ReadAsync())
        {
            var values = new string[rowReader.FieldCount];
            for (var i = 0; i < rowReader.FieldCount; i++)
            {
                values[i] = SqlLiteral(rowReader.IsDBNull(i) ? null : rowReader.GetValue(i));
            }
            await seedWriter.WriteLineAsync($"    INSERT {quotedTable} ({quotedColumns}) VALUES ({string.Join(", ", values)});");
        }
    }
    await seedWriter.WriteLineAsync("    EXEC sys.sp_MSforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';");
    await seedWriter.WriteLineAsync("END;");
    await seedWriter.WriteLineAsync("GO");
    Console.WriteLine($"Wrote development data for {populatedTables.Count} populated tables to {args[3]}.");
}
return 0;

static string NormalizeDefaultConstraintGuard(string statement)
{
    var alterMatch = Regex.Match(
        statement,
        @"ALTER TABLE \[(?<schema>[^\]]+)\]\.\[(?<table>[^\]]+)\] ADD\s+DEFAULT[\s\S]+? FOR \[(?<column>[^\]]+)\]",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    if (!alterMatch.Success)
    {
        return statement;
    }

    var ifMatch = Regex.Match(
        statement,
        @"IF NOT EXISTS \([^\r\n]+type = 'D'\)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    if (!ifMatch.Success)
    {
        return statement;
    }

    var schema = alterMatch.Groups["schema"].Value.Replace("'", "''", StringComparison.Ordinal);
    var table = alterMatch.Groups["table"].Value.Replace("'", "''", StringComparison.Ordinal);
    var column = alterMatch.Groups["column"].Value.Replace("'", "''", StringComparison.Ordinal);
    var guard = $"IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id WHERE dc.parent_object_id = OBJECT_ID(N'[{schema}].[{table}]') AND c.name = N'{column}')";
    return statement.Remove(ifMatch.Index, ifMatch.Length).Insert(ifMatch.Index, guard);
}

static string SqlLiteral(object? value) => value switch
{
    null => "NULL",
    string text => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'",
    char character => "N'" + character.ToString().Replace("'", "''", StringComparison.Ordinal) + "'",
    bool boolean => boolean ? "1" : "0",
    byte[] bytes => "0x" + Convert.ToHexString(bytes),
    DateTime dateTime => "CONVERT(datetime2, '" + dateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture) + "', 126)",
    DateTimeOffset offset => "CONVERT(datetimeoffset, '" + offset.ToString("O", CultureInfo.InvariantCulture) + "', 127)",
    TimeSpan time => "CONVERT(time, '" + time.ToString("c", CultureInfo.InvariantCulture) + "')",
    Guid guid => "CONVERT(uniqueidentifier, '" + guid.ToString("D") + "')",
    float single => single.ToString("R", CultureInfo.InvariantCulture),
    double number => number.ToString("R", CultureInfo.InvariantCulture),
    decimal number => number.ToString(CultureInfo.InvariantCulture),
    IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
    _ => "N'" + Convert.ToString(value, CultureInfo.InvariantCulture)!.Replace("'", "''", StringComparison.Ordinal) + "'"
};
