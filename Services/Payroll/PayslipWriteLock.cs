using System.Data;
using System.Globalization;
using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace HrmsLogin.Services;

internal static class PayslipWriteLock
{
    // Both employee generation and payroll publication must hold the same run-level
    // lock from the first payslip lookup until commit, across application instances.
    public static Task<T?> RunAsync<T>(HrmsDbContext db, int runId, Func<CancellationToken, Task<T>> write,
        CancellationToken ct) where T : class =>
        db.Database.CreateExecutionStrategy().ExecuteAsync<T?>(async token =>
        {
            // Reload the run and rows on retry after a rolled-back attempt.
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock
                    @Resource = @run, @LockMode = N'Exclusive',
                    @LockOwner = N'Transaction', @LockTimeout = 10000;
                SELECT @result;
                """;
            var resource = command.CreateParameter();
            resource.ParameterName = "@run";
            resource.DbType = DbType.String;
            resource.Size = 255;
            resource.Value = "HRMS:Payslips:" + runId.ToString(CultureInfo.InvariantCulture);
            command.Parameters.Add(resource);
            if (Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture) < 0)
                return null;

            var result = await write(token);
            await transaction.CommitAsync(token);
            return result;
        }, ct);
}
