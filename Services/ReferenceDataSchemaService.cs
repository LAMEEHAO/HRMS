using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IReferenceDataSchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>Read-only schema check; installation is an explicitly approved deployment operation.</summary>
public sealed class ReferenceDataSchemaService(HrmsDbContext db) : IReferenceDataSchemaService
{
    public Task EnsureReadyAsync(CancellationToken cancellationToken = default) =>
        HrMasterSchemaReadiness.CheckAsync(db, "Database/ReferenceDataSupport.sql", cancellationToken, typeof(HrmsLogin.Models.ReferenceType), typeof(HrmsLogin.Models.ReferenceValue));
}
