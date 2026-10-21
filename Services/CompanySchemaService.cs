using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface ICompanySchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>Read-only schema check; installation is an explicitly approved deployment operation.</summary>
public sealed class CompanySchemaService(HrmsDbContext db) : ICompanySchemaService
{
    public Task EnsureReadyAsync(CancellationToken cancellationToken = default) =>
        HrMasterSchemaReadiness.CheckAsync(db, "Database/CompanySupport.sql", cancellationToken, typeof(HrmsLogin.Models.Company));
}
