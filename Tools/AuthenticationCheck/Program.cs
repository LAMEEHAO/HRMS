using System.Text.Json;
using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Options;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: AuthenticationCheck <appsettings.json> <database> <password>");
    return 2;
}

using var settings = JsonDocument.Parse(await File.ReadAllTextAsync(args[0]));
var configuredConnection = settings.RootElement.GetProperty("ConnectionStrings").GetProperty("HRMS").GetString()
    ?? throw new InvalidOperationException("Missing HRMS connection string.");
var connection = new SqlConnectionStringBuilder(configuredConnection) { InitialCatalog = args[1] };
var dbOptions = new DbContextOptionsBuilder<HrmsDbContext>()
    .UseSqlServer(connection.ConnectionString)
    .Options;

await using var db = new HrmsDbContext(dbOptions);
await using var transaction = await db.Database.BeginTransactionAsync();
var authentication = new AuthenticationService(
    db,
    new PasswordHasher<UserAccount>(),
    Options.Create(new AuthenticationOptions()));

var expectedAccounts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["system.developer@hrms.local"] = "SYSTEM_DEVELOPER",
    ["super.admin@hrms.local"] = "SUPER_ADMIN",
    ["hr.manager@hrms.local"] = "HR_MANAGER",
    ["manager.supervisor@hrms.local"] = "MANAGER_SUPERVISOR",
    ["employee@hrms.local"] = "EMPLOYEE"
};

foreach (var account in expectedAccounts)
{
    var result = await authentication.AuthenticateAsync(account.Key, args[2], "127.0.0.1", CancellationToken.None);
    if (!result.Succeeded || !string.Equals(result.RoleCode, account.Value, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Authentication verification failed for {account.Key}.");
    }

    Console.WriteLine($"PASS {account.Key} -> {result.RoleName}");
}

await transaction.RollbackAsync();
return 0;
