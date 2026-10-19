using System.Text.RegularExpressions;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class EmergencyAccessMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact] public async Task ExplicitMigrationIsRepeatablePreservesRecordsEnforcesFksAndProtectsRawSqlAudit() {
        await using var db=fixture.NewContext();
        Assert.StartsWith("HRMS_Tests_",db.Database.GetDbConnection().Database);
        var userId=await fixture.AddUserAsync("migration-"+Guid.NewGuid()+"@example.invalid");
        db.AuditLogs.Add(new AuditLog{UserId=userId,EntityType="Preserved",ActionDescription="Do not change",CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        var original=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==userId);var count=await db.AuditLogs.CountAsync();
        // Only empty feature tables in a disposable fixture are removed to rehearse the migration.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.emergency_access_sessions; DROP TABLE dbo.emergency_mfa_credentials; DROP TABLE dbo.emergency_login_revocations; DROP TABLE dbo.emergency_access_grants;");
        Assert.False(await EmergencyAccessService.SchemaReadyAsync(db,default));
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"Database","116_IndividualEmergencyAccess.sql")))root=root.Parent;Assert.NotNull(root);
        var text=await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","116_IndividualEmergencyAccess.sql"));
        var batches=Regex.Split(text,@"^GO\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase).Where(b=>!string.IsNullOrWhiteSpace(b)).ToArray();
        await db.Database.OpenConnectionAsync();
        var denied=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(batches[0]));Assert.Equal(51159,denied.Number);
        await db.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key=N'HRMS_EmergencySchemaApproved',@value=1;");
        for(var repeat=0;repeat<2;repeat++)foreach(var batch in batches)await db.Database.ExecuteSqlRawAsync(batch);
        Assert.True(await EmergencyAccessService.SchemaReadyAsync(db,default));Assert.Equal(count,await db.AuditLogs.CountAsync());
        var after=await db.Users.AsNoTracking().SingleAsync(u=>u.Id==userId);Assert.Equal(original.PasswordHash,after.PasswordHash);Assert.Equal(original.EmployeeId,after.EmployeeId);
        var raw=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.audit_logs SET action_description=N'tamper' WHERE user_id={userId}"));Assert.Equal(51160,raw.Number);
        raw=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.audit_logs WHERE user_id={userId}"));Assert.Equal(51160,raw.Number);
        await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync("INSERT dbo.emergency_login_revocations(UserId,RevokedAt) VALUES(-999,SYSUTCDATETIME())"));
        db.AuditLogs.Add(new AuditLog{UserId=userId,EntityType="Preserved",ActionDescription="Append permitted",CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        Assert.Equal(count+1,await db.AuditLogs.CountAsync());
        var payroll=new PayrollAuditLog{PayrollRunId=1,EmployeeId=1,FieldName="Test",ModifiedBy="Fixture"};db.Add(payroll);await db.SaveChangesAsync();
        var payrollDenied=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.PayrollAuditLogs WHERE Id={payroll.Id}"));Assert.Equal(51161,payrollDenied.Number);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","117_VerifyIndividualEmergencyAccess.sql")));
    }
}
