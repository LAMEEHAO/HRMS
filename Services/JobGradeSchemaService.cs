using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IJobGradeSchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>Read-only schema check; installation is an explicitly approved deployment operation.</summary>
public sealed class JobGradeSchemaService(HrmsDbContext db) : IJobGradeSchemaService
{
    public Task EnsureReadyAsync(CancellationToken cancellationToken = default) =>
        HrMasterSchemaReadiness.CheckAsync(db, "Database/JobGradeSupport.sql", cancellationToken, typeof(HrmsLogin.Models.JobGrade), typeof(HrmsLogin.Models.CompanyJobGrade));
}
