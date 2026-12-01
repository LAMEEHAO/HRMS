using System.Data;
using Microsoft.Data.SqlClient;

namespace HrmsLogin.Services;

internal static class PayslipEncryptionStaging
{
    internal static async Task RunAsync(string connectionString, PayslipAmountEncryption encryption)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);

        var amounts = PayslipAmountEncryption.Columns;
        var protectedColumns = amounts.Select(column => "[Protected_" + column + "]").ToArray();
        var originalColumns = string.Join(", ", amounts.Select(column => "[" + column + "]"));
        for (var i = 0; i < amounts.Length; i++)
        {
            using var stage = Command($"""
                IF COL_LENGTH('dbo.Payslips', 'Protected_{amounts[i]}') IS NULL
                    ALTER TABLE dbo.Payslips ADD {protectedColumns[i]} varbinary(max) NULL;
                """);
            await stage.ExecuteNonQueryAsync();
        }

        using var update = Command("UPDATE dbo.Payslips SET " + string.Join(", ",
            protectedColumns.Select((column, index) => $"{column} = @value{index}")) + " WHERE PayslipID = @id;");
        update.Parameters.Add("@id", SqlDbType.Int);
        var values = amounts.Select((_, index) => update.Parameters.Add($"@value{index}", SqlDbType.VarBinary, -1)).ToArray();
        int? lastId = null;
        long count = 0;
        while (true)
        {
            using var batch = Command($"SELECT TOP (250) PayslipID, {originalColumns} FROM dbo.Payslips " +
                "WHERE @lastId IS NULL OR PayslipID > @lastId ORDER BY PayslipID;");
            batch.Parameters.Add("@lastId", SqlDbType.Int).Value = (object?)lastId ?? DBNull.Value;
            var rows = new List<(int Id, byte[]?[] Payloads)>();
            await using (var reader = await batch.ExecuteReaderAsync())
                while (await reader.ReadAsync())
                {
                    var payloads = new byte[]?[amounts.Length];
                    for (var i = 0; i < amounts.Length; i++)
                        if (!reader.IsDBNull(i + 1))
                            payloads[i] = encryption.Protect(amounts[i], reader.GetDecimal(i + 1));
                    rows.Add((reader.GetInt32(0), payloads));
                }
            if (rows.Count == 0)
                break;
            foreach (var row in rows)
            {
                update.Parameters["@id"].Value = row.Id;
                for (var i = 0; i < values.Length; i++)
                    values[i].Value = (object?)row.Payloads[i] ?? DBNull.Value;
                if (await update.ExecuteNonQueryAsync() != 1)
                    throw new InvalidOperationException("A payslip could not be updated.");
            }
            lastId = rows[^1].Id;
            count += rows.Count;
        }

        using (var verify = Command($"SELECT {originalColumns}, {string.Join(", ", protectedColumns)} FROM dbo.Payslips;"))
        await using (var reader = await verify.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                for (var i = 0; i < amounts.Length; i++)
                {
                    var stored = i + amounts.Length;
                    if (reader.IsDBNull(i) != reader.IsDBNull(stored) || (!reader.IsDBNull(i) &&
                        encryption.Unprotect(amounts[i], reader.GetFieldValue<byte[]>(stored)) != reader.GetDecimal(i)))
                        throw new InvalidOperationException("A protected payslip amount differs from its source.");
                }

        await transaction.CommitAsync();
        Console.WriteLine($"Staged and verified {count} test payslips.");

        SqlCommand Command(string sql) => new(sql, connection, transaction) { CommandTimeout = 120 };
    }
}
