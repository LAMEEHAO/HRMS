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
            .AddUserSecrets<HrmsDbContextFactory>(optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("HRMS")
            ?? throw new InvalidOperationException("Connection string 'HRMS' is not configured.");
        var target = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
        if (target.DataSource != "127.0.0.1,14345" || target.InitialCatalog != "HRMS"
            || !string.IsNullOrEmpty(target.FailoverPartner) || !string.IsNullOrEmpty(target.AttachDBFilename))
            throw new InvalidOperationException("This personal project requires the Docker database at 127.0.0.1:14345.");
        var options = new DbContextOptionsBuilder<HrmsDbContext>()
            .UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(3))
            .Options;
        return new HrmsDbContext(options, companyAuthorization: Microsoft.Extensions.Options.Options.Create(
            new HrmsLogin.Options.CompanyAuthorizationOptions { Enabled = configuration.GetValue<bool>("CompanyAuthorization:Enabled") }));
    }
}
