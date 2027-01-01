using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

var mode = args.FirstOrDefault() ?? "--inspect";
var layout = args.Contains("--hr-setup");
var verificationFile = layout ? "Database/132_VerifyCompanyBrowseHrSetup.sql" : "Database/130_VerifyCompanyBrowsePages.sql";
if (mode is not ("--inspect" or "--apply" or "--verify" or "--rehearse")) throw new InvalidOperationException("Use --inspect, --verify, --rehearse or --apply --approved.");
if (mode == "--apply" && !args.Contains("--approved")) throw new InvalidOperationException("Database changes require --approved.");
var root = Directory.GetCurrentDirectory();
if (!File.Exists(Path.Combine(root, "HRMS.Login.csproj"))) throw new InvalidOperationException("Run from the HQHRMS repository root.");
var config = new ConfigurationBuilder().SetBasePath(root).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true)
    .AddUserSecrets("lameehao-hrms-personal-development").AddEnvironmentVariables().Build();
var connection = new SqlConnectionStringBuilder(config.GetConnectionString("HRMS") ?? throw new InvalidOperationException("HRMS connection missing."));
if (connection.InitialCatalog != "HRMS") throw new InvalidOperationException("This deployment tool only targets the explicitly approved HRMS database.");
await using var sql = new SqlConnection(connection.ConnectionString); await sql.OpenAsync();
await using var command = sql.CreateCommand(); command.CommandTimeout = 90;
if (mode == "--inspect")
{
    command.CommandText = "SELECT m.module_code,m.module_name,m.route_slug,m.workspace_scope,m.data_scope,m.is_active,p.module_code AS parent_code FROM dbo.modules m LEFT JOIN dbo.modules p ON p.id=m.parent_module_id WHERE m.module_code IN ('SYSTEM','HR_SETUP','COMPANY','COMPANY_DIRECTORY','MY_COMPANIES') ORDER BY m.id; SELECT COUNT_BIG(*) AS companies FROM dbo.companies; SELECT COUNT_BIG(*) AS company_assignments FROM dbo.user_company_access;";
    await using var reader = await command.ExecuteReaderAsync();
    do { while (await reader.ReadAsync()) Console.WriteLine(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(i => $"{reader.GetName(i)}={reader.GetValue(i)}"))); } while (await reader.NextResultAsync());
    Console.WriteLine("Read-only inspection. No data changed."); return;
}
if (mode == "--verify")
{
    command.CommandText = await File.ReadAllTextAsync(Path.Combine(root, verificationFile));
    await command.ExecuteNonQueryAsync(); Console.WriteLine("PASS read-only registration verification."); return;
}
await using var transaction = (SqlTransaction)await sql.BeginTransactionAsync(); command.Transaction = transaction;
try
{
    command.CommandText = layout ? "EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowseHrSetup',@value=1;" : "EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowsePages',@value=1;"; await command.ExecuteNonQueryAsync();
    command.CommandText = await File.ReadAllTextAsync(Path.Combine(root, layout ? "Database/131_CompanyBrowseHrSetup.sql" : "Database/129_CompanyBrowsePages.sql")); await command.ExecuteNonQueryAsync();
    command.CommandText = await File.ReadAllTextAsync(Path.Combine(root, verificationFile)); await command.ExecuteNonQueryAsync();
    if (mode == "--rehearse") { await transaction.RollbackAsync(); Console.WriteLine("PASS registration rehearsal; rolled back. No saved changes."); }
    else { await transaction.CommitAsync(); Console.WriteLine("PASS registration applied. No permission grants, company assignments, accounts, employees, payroll or audit records were changed."); }
}
catch { try { await transaction.RollbackAsync(); } catch (InvalidOperationException) { } throw; }
