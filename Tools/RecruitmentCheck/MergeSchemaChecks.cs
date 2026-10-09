using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

internal static class MergeSchemaChecks
{
    // Metadata only. Never run migrations or read employee/payroll values.
    public static async Task RunAsync(HrmsDbContext db)
    {
        var actual = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT s.name, t.name, c.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id JOIN sys.columns c ON c.object_id=t.object_id";
            using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var table = reader.GetString(0) + "." + reader.GetString(1);
                if (!actual.TryGetValue(table, out var columns)) actual[table] = columns = new(StringComparer.OrdinalIgnoreCase);
                columns.Add(reader.GetString(2));
            }
        }
        var failures = 0; var checkedTables = new HashSet<string>();
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var tableName = entity.GetTableName();
            if (tableName is null) continue;
            var schema = entity.GetSchema() ?? "dbo"; var table = schema + "." + tableName;
            checkedTables.Add(table);
            var store = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(tableName, entity.GetSchema());
            var expected = entity.GetProperties().Select(p => p.GetColumnName(store)).Where(c => c is not null).Distinct();
            if (!actual.TryGetValue(table, out var columns)) { Console.WriteLine("MISSING TABLE " + table); failures++; continue; }
            foreach (var column in expected)
                if (!columns.Contains(column!)) { Console.WriteLine("MISSING COLUMN " + table + "." + column); failures++; }
        }
        Console.WriteLine($"Schema metadata audit: {checkedTables.Count} mapped tables; {failures} missing mappings. No database changes performed.");
        if (failures > 0) Environment.ExitCode = 1;
    }
}
