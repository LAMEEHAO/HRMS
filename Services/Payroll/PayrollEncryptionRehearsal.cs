using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace HrmsLogin.Services;

internal static class PayrollEncryptionRehearsal
{
    internal static async Task RunAsync(string connectionString, IDataProtectionProvider provider)
    {
        var protector = provider.CreateProtector("HRMS.Payroll.EncryptionRehearsal.v1");
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        using var snapshot = new DataTable();
        snapshot.Columns.Add("PayslipId", typeof(int));
        snapshot.Columns.Add("Payload", typeof(byte[]));

        await using (var select = new SqlCommand("""
            SELECT TOP (500) PayslipID, BasicSalary, GrossPay, TotalDeductions, NetPay
            FROM dbo.Payslips ORDER BY PayslipID;
            """, connection))
        await using (var reader = await select.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                var id = reader.GetInt32(0);
                var amounts = new Amounts(reader.GetDecimal(1), reader.GetDecimal(2),
                    reader.GetDecimal(3), reader.GetDecimal(4));
                var bytes = JsonSerializer.SerializeToUtf8Bytes(amounts);
                try { snapshot.Rows.Add(id, protector.CreateProtector(id.ToString(System.Globalization.CultureInfo.InvariantCulture)).Protect(bytes)); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
        }
        if (snapshot.Rows.Count == 0)
            throw new InvalidOperationException("The test database needs sample payslips.");

        await using (var create = new SqlCommand("""
            CREATE TABLE #EncryptedPayslipPilot (PayslipId int PRIMARY KEY, Payload varbinary(max) NOT NULL);
            """, connection))
            await create.ExecuteNonQueryAsync();

        using (var copy = new SqlBulkCopy(connection))
        {
            copy.DestinationTableName = "#EncryptedPayslipPilot";
            await copy.WriteToServerAsync(snapshot);
        }

        await using var verify = new SqlCommand("""
            SELECT p.PayslipID, e.Payload, p.BasicSalary, p.GrossPay, p.TotalDeductions, p.NetPay
            FROM #EncryptedPayslipPilot e JOIN dbo.Payslips p ON p.PayslipID = e.PayslipId;
            """, connection);
        await using var rows = await verify.ExecuteReaderAsync();
        var verified = 0;
        while (await rows.ReadAsync())
        {
            var id = rows.GetInt32(0);
            var bytes = protector.CreateProtector(id.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Unprotect(rows.GetFieldValue<byte[]>(1));
            try
            {
                var actual = JsonSerializer.Deserialize<Amounts>(bytes);
                var expected = new Amounts(rows.GetDecimal(2), rows.GetDecimal(3), rows.GetDecimal(4), rows.GetDecimal(5));
                if (actual != expected)
                    throw new InvalidOperationException("A payslip amount did not survive the encryption round trip.");
                verified++;
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        if (verified != snapshot.Rows.Count)
            throw new InvalidOperationException("The test payslips changed during the rehearsal.");
        Console.WriteLine($"Verified {verified} test payslips. All four amounts round-tripped exactly.");
    }

    private sealed record Amounts(decimal BasicSalary, decimal GrossPay, decimal TotalDeductions, decimal NetPay);
}
