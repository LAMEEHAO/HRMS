using HrmsLogin.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HRMS.Tests;

public sealed class RequisitionHrReviewMigrationTests(SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task HrReview_migration_requires_approval_preserves_legacy_and_is_repeatable()
    {
        await using var db=fixture.NewContext();
        var type=new ReferenceType{TypeCode="REQUISITION_STATUS",Name="Requisition",IsActive=true};db.Add(type);await db.SaveChangesAsync();
        var status=new ReferenceValue{ReferenceTypeId=type.Id,ValueCode="SUBMITTED",ValueName="Submitted",IsActive=true};db.Add(status);await db.SaveChangesAsync();
        db.Companies.Add(new(){Id=1,CompanyCode="LEGACY",CompanyName="Legacy company",IsActive=true});db.Users.Add(new(){Id=1,Email="legacy@invalid.test",PasswordHash="unused",IsActive=true});await db.SaveChangesAsync();
        var request=new JobRequisition{CompanyId=1,RequisitionNo="LEGACY-1",StatusId=status.Id,FirstApproverId=1,ApprovalLevels=2,Justification="Legacy data retained"};db.Add(request);await db.SaveChangesAsync();
        var original=request.RowVersion.ToArray();
        db.Add(new JobRequisitionApproval{RequisitionId=request.Id,LevelNo=1,ApproverUserId=1,Decision="APPROVED",Comment="Legacy decision retained"});await db.SaveChangesAsync();
        // Exact empty test-only tables, never a live database.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE dbo.requisition_hr_events; DROP TABLE dbo.requisition_hr_routes; DROP TABLE dbo.requisition_hr_rules;");
        var root=new DirectoryInfo(AppContext.BaseDirectory);while(root!=null&&!File.Exists(Path.Combine(root.FullName,"Database","099_RequisitionHrReview.sql")))root=root.Parent;Assert.NotNull(root);
        var migration=await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","099_RequisitionHrReview.sql"));
        var error=await Assert.ThrowsAsync<SqlException>(()=>db.Database.ExecuteSqlRawAsync(migration));Assert.Equal(55991,error.Number);
        var approved="EXEC sys.sp_set_session_context @key=N'HRMS_HrReviewApproved',@value=1;\n"+migration;
        await db.Database.ExecuteSqlRawAsync(approved);await db.Database.ExecuteSqlRawAsync(approved);
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(Path.Combine(root.FullName,"Database","100_VerifyRequisitionHrReview.sql")));
        var after=await db.Set<JobRequisition>().AsNoTracking().SingleAsync(r=>r.Id==request.Id);Assert.Equal(original,after.RowVersion);Assert.Equal("Legacy data retained",after.Justification);Assert.Equal(1,after.FirstApproverId);
        Assert.Equal("Legacy decision retained",(await db.Set<JobRequisitionApproval>().SingleAsync()).Comment);Assert.Empty(await db.Set<RequisitionHrRoute>().ToListAsync());
        Assert.True(await db.ReferenceValues.AnyAsync(v=>v.ValueCode=="RETURNED"));
        db.Add(new RequisitionHrRule{CompanyId=1,ReviewerUserId=1,CreatedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        db.Add(new RequisitionHrRule{CompanyId=1,ReviewerUserId=1,CreatedAt=DateTimeOffset.UtcNow});await Assert.ThrowsAsync<DbUpdateException>(()=>db.SaveChangesAsync());
    }
}
