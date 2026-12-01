using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HrmsLogin.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HrmsLogin.Services;

public sealed class PayslipAmountEncryption(IDataProtectionProvider provider)
{
    internal static readonly string[] Columns = typeof(Payslip).GetProperties()
        .Where(property => property.PropertyType == typeof(decimal) || property.PropertyType == typeof(decimal?))
        .Select(property => property.Name).ToArray();

    internal void Configure(ModelBuilder builder)
    {
        foreach (var column in Columns)
        {
            builder.Entity<Payslip>().Property(column).HasColumnName("Protected_" + column)
                .HasColumnType("varbinary(max)")
                .HasConversion(new ValueConverter<decimal, byte[]>(
                    amount => Protect(column, amount), bytes => Unprotect(column, bytes)));
        }
    }

    internal byte[] Protect(string column, decimal amount)
    {
        var bytes = Encoding.UTF8.GetBytes(amount.ToString(CultureInfo.InvariantCulture));
        try { return ForColumn(column).Protect(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal decimal Unprotect(string column, byte[] ciphertext)
    {
        var bytes = ForColumn(column).Unprotect(ciphertext);
        try { return decimal.Parse(Encoding.UTF8.GetString(bytes), CultureInfo.InvariantCulture); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private IDataProtector ForColumn(string column) => provider.CreateProtector("HRMS.Payroll.PayslipAmount.v1", column);
}
