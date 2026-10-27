using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace HrmsLogin.Data;

public sealed class HrmsDbContextFactory : IDesignTimeDbContextFactory<HrmsDbContext>
{
    public HrmsDbContext CreateDbContext(string[] args)
    {
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";
        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("HRMS")
            ?? throw new InvalidOperationException("Connection string 'HRMS' is not configured.");
        var options = new DbContextOptionsBuilder<HrmsDbContext>()
            .UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3))
            .Options;
        return new HrmsDbContext(options, companyAuthorization: Microsoft.Extensions.Options.Options.Create(
            new HrmsLogin.Options.CompanyAuthorizationOptions { Enabled = configuration.GetValue<bool>("CompanyAuthorization:Enabled") }));
    }
}
