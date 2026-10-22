using System.Text.RegularExpressions;
using HrmsLogin.Data;
using HrmsLogin.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class RecruitmentFormVersionMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task UpgradeAndReplayPreserveExistingApplicationsAndAuditHistory()
    {
        await using var db = fixture.NewContext();
        var application = new JobApplication
        {
            AppliedCompanyId = 123,
            ApplicationNo = "MIGRATION-OLD",
            ApplicationDate = DateTimeOffset.UtcNow
        };
        var audit = new AuditLog { EntityType = "JobApplication", CreatedAt = DateTimeOffset.UtcNow };
        db.Add(application); db.AuditLogs.Add(audit); await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NULL
                CREATE TABLE dbo.hrms_setup_versions(version_key nvarchar(200) NOT NULL PRIMARY KEY);
            ALTER TABLE dbo.job_applications DROP COLUMN form_config_version;
            """);
        await Execute(db, "133_RecruitmentFormVersioning.sql");
        await Execute(db, "133_RecruitmentFormVersioning.sql");
        await Execute(db, "134_VerifyRecruitmentFormVersioning.sql");
        db.ChangeTracker.Clear();
        var saved = await db.Set<JobApplication>().SingleAsync(x => x.Id == application.Id);
        Assert.Null(saved.FormConfigVersion);
        Assert.Equal("MIGRATION-OLD", saved.ApplicationNo);
        saved.FormConfigVersion = 2;
        await db.SaveChangesAsync();
        Assert.True(await db.AuditLogs.AnyAsync(x => x.Id == audit.Id));
        Assert.Equal(2, await db.Set<JobApplication>().AsNoTracking().Where(x => x.Id == application.Id)
            .Select(x => x.FormConfigVersion).SingleAsync());
    }

    private static async Task Execute(HrmsDbContext db, string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "HRMS.Login.csproj"))) root = root.Parent;
        var sql = await File.ReadAllTextAsync(Path.Combine(root!.FullName, "Database", name));
        foreach (var batch in Regex.Split(sql, @"^\s*GO\s*(?:--.*)?$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            if (!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
    }
}
