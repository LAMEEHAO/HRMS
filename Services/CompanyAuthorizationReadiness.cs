using HrmsLogin.Data;
using HrmsLogin.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HrmsLogin.Services;

/// <summary>Read-only deployment check; never creates schema or enables the feature.</summary>
public sealed class CompanyAuthorizationReadiness(IServiceScopeFactory scopes, IOptions<CompanyAuthorizationOptions> options) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HrmsDbContext>();
        var ready = await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN OBJECT_ID('dbo.user_company_roles','U') IS NOT NULL
                AND OBJECT_ID('dbo.user_platform_roles','U') IS NOT NULL
                AND OBJECT_ID('dbo.company_authorization_migrations','U') IS NOT NULL THEN 1 ELSE 0 END AS Value
            """).SingleAsync(ct);
        if (ready != 1) throw new InvalidOperationException("CompanyAuthorization requires the separately approved 135 migration. Disable the feature until deployment is verified.");
        var completed = await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM dbo.company_authorization_migrations WHERE version=1").SingleAsync(ct);
        if (completed != 1) throw new InvalidOperationException("Company authorization migration is incomplete. Do not enable it.");
    }
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
