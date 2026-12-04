using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class LeavePayrollMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    private static async Task Execute(HrmsDbContext db, string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "HRMS.Login.csproj"))) root = root.Parent;
        var sql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "Database", name));
        foreach (var batch in Regex.Split(sql, @"^\s*GO\s*(?:--.*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
    }

    [Fact]
    public async Task PayrollAndCalendarScriptsCanBeReplayedWithoutDeletingRecords()
    {
        await using var db = fixture.NewContext();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var company = new Company { CompanyCode = "MIGRATION", CompanyName = "Migration", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
            db.Companies.Add(company); await db.SaveChangesAsync();
            db.CompanyWorkingDays.Add(new CompanyWorkingDay { CompanyId = company.Id, DayOfWeek = DayOfWeek.Monday, IsWorkingDay = true, WorkingHours = 7.5m });
            await db.SaveChangesAsync();
            // Exercise the initial upgrade, not only the already-current EF model.
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @drop nvarchar(max) = N'';
                SELECT @drop = N'ALTER TABLE dbo.PayrollItems DROP CONSTRAINT ' + QUOTENAME(dc.name)
                FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id=dc.parent_object_id AND c.column_id=dc.parent_column_id
                WHERE dc.parent_object_id=OBJECT_ID(N'dbo.PayrollItems') AND c.name=N'IsManuallyAdjusted';
                IF @drop <> N'' EXEC sp_executesql @drop;
                ALTER TABLE dbo.PayrollItems DROP COLUMN IsManuallyAdjusted;
                """);
            for (var pass = 0; pass < 2; pass++)
            {
                await Execute(db, "Payroll/091_PayrollDisputesClaimsShifts.sql");
                await Execute(db, "Payroll/092_BranchEpfShifts.sql");
                await Execute(db, "Leave/092_CompanyCalendarShifts.sql");
            }
            var day = await db.CompanyWorkingDays.AsNoTracking().SingleAsync(x => x.CompanyId == company.Id);
            Assert.Equal(7.5m, day.WorkingHours);
            await tx.RollbackAsync();
        });
    }

    [Fact]
    public async Task DuplicateCalendarRowsFailWithoutDiscardingEitherSchedule()
    {
        await using var db = fixture.NewContext();
        var company = new Company { CompanyCode = "DUPCAL", CompanyName = "Duplicate calendar", IsActive = true, CreatedAt = DateTimeOffset.UtcNow };
        db.Companies.Add(company); await db.SaveChangesAsync();
        db.CompanyWorkingDays.AddRange(
            new CompanyWorkingDay { CompanyId = company.Id, DayOfWeek = DayOfWeek.Tuesday, IsWorkingDay = true, WorkingHours = 8 },
            new CompanyWorkingDay { CompanyId = company.Id, DayOfWeek = DayOfWeek.Tuesday, IsWorkingDay = false, WorkingHours = 0 });
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<SqlException>(() => Execute(db, "Leave/092_CompanyCalendarShifts.sql"));
        Assert.Equal(51000, error.Number);
        Assert.Equal(2, await db.CompanyWorkingDays.CountAsync(x => x.CompanyId == company.Id));
        // Only remove this test's rows so other tests can verify valid migrations.
        db.CompanyWorkingDays.RemoveRange(await db.CompanyWorkingDays.Where(x => x.CompanyId == company.Id).ToListAsync());
        await db.SaveChangesAsync();
    }
}
