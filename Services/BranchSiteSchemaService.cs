using HrmsLogin.Data;
using Microsoft.EntityFrameworkCore;

namespace HrmsLogin.Services;

public interface IBranchSiteSchemaService
{
    Task EnsureReadyAsync(CancellationToken cancellationToken = default);
}

/// <summary>Read-only schema check; installation is an explicitly approved deployment operation.</summary>
public sealed class BranchSiteSchemaService(HrmsDbContext db) : IBranchSiteSchemaService
{
    public Task EnsureReadyAsync(CancellationToken cancellationToken = default) =>
        HrMasterSchemaReadiness.CheckAsync(db, "Database/BranchSiteSupport.sql", cancellationToken, typeof(HrmsLogin.Models.BranchSite));
}
