using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IPositionSchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>Read-only schema check; installation is an explicitly approved deployment operation.</summary>
public sealed class PositionSchemaService(HrmsDbContext db) : IPositionSchemaService
{
    public Task EnsureReadyAsync(CancellationToken cancellationToken = default) =>
        HrMasterSchemaReadiness.CheckAsync(db, "Database/PositionSupport.sql", cancellationToken, typeof(HrmsLogin.Models.Position));
}
