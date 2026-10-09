using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

const string UserSecretsId = "hqhrms-local-development";

var projectDirectory = ReadArgument(args, "--project-dir") ?? Directory.GetCurrentDirectory();
projectDirectory = Path.GetFullPath(projectDirectory);
var verifyOnly = args.Contains("--verify-only", StringComparer.OrdinalIgnoreCase);
var recruitmentOnly = args.Contains("--recruitment-only", StringComparer.OrdinalIgnoreCase);
var sharedDocumentsOnly = args.Contains("--shared-documents-only", StringComparer.OrdinalIgnoreCase);
var rehearsal = args.Contains("--rehearse", StringComparer.OrdinalIgnoreCase);

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__HRMS")
    ?? ReadUserSecret(UserSecretsId, "ConnectionStrings:HRMS")
    ?? throw new InvalidOperationException(
        "ConnectionStrings:HRMS is not configured. Run the dotnet user-secrets command shown in README.md, "
        + "or set the ConnectionStrings__HRMS environment variable, and try again.");

var builder = new SqlConnectionStringBuilder(connectionString);
if (string.IsNullOrWhiteSpace(builder.InitialCatalog))
    throw new InvalidOperationException("The HRMS connection string must include Database=HRMS (or another database name).");

Console.WriteLine($"Connecting to SQL Server '{builder.DataSource}' and database '{builder.InitialCatalog}'...");

await using var connection = new SqlConnection(builder.ConnectionString);
await connection.OpenAsync();

await GuardAgainstLegacyStringIdsAsync(connection);

var setupScripts = new[]
{
    "Database/002_BaselineSchema.sql",
    "Database/AuthenticationSupport.sql",
    "Database/CompanyMasterSupport.sql",
    "Database/BranchSiteSupport.sql",
    "Database/DepartmentSupport.sql",
    "Database/PositionSupport.sql",
    "Database/JobGradeSupport.sql",
    "Database/ReferenceDataSupport.sql",
    "Database/003_DevelopmentSeed.sql",
    "Database/AuthenticationSupport.sql",
    "Database/CompanyMasterSupport.sql",
    "Database/BranchSiteSupport.sql",
    "Database/DepartmentSupport.sql",
    "Database/PositionSupport.sql",
    "Database/JobGradeSupport.sql",
    "Database/ReferenceDataSupport.sql",
    "Database/005_ModuleSetup.sql",
    "Database/006_NavigationPermissions.sql",
    "Database/008_AccessMatrixDefaults.sql",
    "Database/009_SystemParameterSetup.sql",
    "Database/011_CompanyContext.sql",
    "Database/013_CompanyScopedSystemSetup.sql",
    "Database/019_SystemParameterInheritance.sql",
    "Database/021_SystemAdministrationAndCompanyContext.sql",
    "Database/023_CustomRolesAndSeedCleanup.sql",
    "Database/025_EmployeeLifecycle.sql",
    "Database/027_RecruitmentConversion.sql",
    "Database/029_CompleteDemoCleanup.sql",
    "Database/031_AddEmployeeModule.sql",
    "Database/033_RemoveEmployeeProfileSection.sql",
    "Database/035_EmployeeListSensitive.sql",
    "Database/037_DefaultNewUserPassword.sql",
    "Database/039_ConsolidateEmploymentManagement.sql",
    "Database/041_ConsolidateEmployeeExit.sql",
    "Database/043_FlattenEmployeeManagementMenu.sql",
    "Database/045_RemoveRetiredModuleAccess.sql",
    "Database/047_SharedDataProtectionKeys.sql",
    "Database/049_SharedFormSubmissionTokens.sql",
    "Database/051_AssetManagement.sql",
    "Database/053_ConsolidateRecruitmentMenu.sql",
    "Database/055_RecruitmentWorkflow.sql", "Database/057_RecruitmentReferences.sql", "Database/059_RecruitmentNavigation.sql", "Database/061_RecruitmentHardening.sql", "Database/063_RecruitmentWelcomeCompatibility.sql", "Database/065_RecruitmentPasswordTokenMapping.sql", "Database/067_RecruitmentManagerAccess.sql", "Database/069_RecruitmentToolsNavigation.sql", "Database/071_RequisitionApprovalFlow.sql", "Database/073_RemoveRedundantRecruitmentPages.sql", "Database/075_RequisitionVacancyPhaseOne.sql", "Database/077_CrossCompanyRequisitionRequesters.sql", "Database/079_RecruitmentApplicationScreening.sql", "Database/081_RecruitmentEmployeeFillUp.sql"
};

var verificationScripts = new[]
{
    "Database/007_VerifyItSetup.sql",
    "Database/010_VerifySystemSetup.sql",
    "Database/012_VerifyCompanyContext.sql",
    "Database/014_VerifyCompanyScopedSystemSetup.sql",
    "Database/020_VerifySystemParameterInheritance.sql",
    "Database/022_VerifySystemAdministrationAndCompanyContext.sql",
    "Database/024_VerifyCustomRolesAndSeedCleanup.sql",
    "Database/026_VerifyEmployeeLifecycle.sql",
    "Database/028_VerifyRecruitmentConversion.sql",
    "Database/030_VerifyDemoCleanup.sql",
    "Database/032_VerifyAddEmployeeModule.sql",
    "Database/034_VerifyRemoveEmployeeProfileSection.sql",
    "Database/036_VerifyEmployeeListSensitive.sql",
    "Database/038_VerifyDefaultNewUserPassword.sql",
    "Database/040_VerifyConsolidateEmploymentManagement.sql",
    "Database/042_VerifyConsolidateEmployeeExit.sql",
    "Database/044_VerifyFlattenEmployeeManagementMenu.sql",
    "Database/046_VerifyModuleAccessAlignment.sql",
    "Database/048_VerifySharedDataProtectionKeys.sql",
    "Database/050_VerifySharedFormSubmissionTokens.sql",
    "Database/052_VerifyAssetManagement.sql",
    "Database/054_VerifyConsolidateRecruitmentMenu.sql",
    "Database/056_VerifyRecruitmentWorkflow.sql", "Database/058_VerifyRecruitmentReferences.sql", "Database/060_VerifyRecruitmentNavigation.sql", "Database/062_VerifyRecruitmentHardening.sql", "Database/064_VerifyRecruitmentWelcomeCompatibility.sql", "Database/066_VerifyRecruitmentPasswordTokenMapping.sql", "Database/068_VerifyRecruitmentManagerAccess.sql", "Database/070_VerifyRecruitmentToolsNavigation.sql", "Database/072_VerifyRequisitionApprovalFlow.sql", "Database/074_VerifyRemoveRedundantRecruitmentPages.sql", "Database/076_VerifyRequisitionVacancyPhaseOne.sql", "Database/078_VerifyCrossCompanyRequisitionRequesters.sql", "Database/080_VerifyRecruitmentApplicationScreening.sql", "Database/082_VerifyRecruitmentEmployeeFillUp.sql"
};

setupScripts = setupScripts.Append("Database/083_RecruitmentSharedDocumentStorage.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/084_VerifyRecruitmentSharedDocumentStorage.sql").ToArray();
var scripts = verifyOnly ? verificationScripts : setupScripts.Concat(verificationScripts);
if (recruitmentOnly) scripts = scripts.Where(path => int.TryParse(Path.GetFileName(path)[..3], out var number) && number >= 55);
if (sharedDocumentsOnly) scripts = scripts.Where(path => Path.GetFileName(path).StartsWith("083_") || Path.GetFileName(path).StartsWith("084_"));
if (rehearsal && !recruitmentOnly && !sharedDocumentsOnly) throw new InvalidOperationException("Rehearsal is limited to --recruitment-only or --shared-documents-only.");
await using var rehearsalTransaction = rehearsal ? (SqlTransaction)await connection.BeginTransactionAsync() : null;
foreach (var relativePath in scripts)
{
    var fullPath = Path.Combine(projectDirectory, relativePath);
    if (!File.Exists(fullPath))
        throw new FileNotFoundException($"Database script not found: {relativePath}", fullPath);

    Console.WriteLine($"Applying {relativePath}");
    var sql = await File.ReadAllTextAsync(fullPath);
    var batches = Regex.Split(
        sql,
        @"^\s*GO\s*(?:--.*)?$",
        RegexOptions.Multiline | RegexOptions.IgnoreCase);

    try
    {
        foreach (var batch in batches.Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await using var command = new SqlCommand(batch, connection, rehearsalTransaction) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
        }
    }
    catch (SqlException exception)
    {
        if (sharedDocumentsOnly)
        {
            await using var diagnostic = new SqlCommand("SELECT c.name, TYPE_NAME(c.user_type_id), c.max_length, c.is_nullable FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.recruitment_stored_files') ORDER BY c.column_id", connection, rehearsalTransaction);
            await using var reader = await diagnostic.ExecuteReaderAsync();
            while (await reader.ReadAsync()) Console.WriteLine($"Storage column: {reader.GetString(0)} {reader.GetString(1)} length={reader.GetInt16(2)} nullable={reader.GetBoolean(3)}");
        }
        throw new InvalidOperationException(
            $"{relativePath} failed with SQL Server error {exception.Number}: {exception.Message}",
            exception);
    }
}

if (rehearsalTransaction is not null) { await rehearsalTransaction.RollbackAsync(); Console.WriteLine("Recruitment rehearsal verified and rolled back; no schema changes retained."); }

if (!verifyOnly && !recruitmentOnly && !sharedDocumentsOnly)
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddDataProtection()
        .SetApplicationName("HQHRMS")
        .SetDefaultKeyLifetime(TimeSpan.FromDays(90))
        .AddKeyManagementOptions(options => options.XmlRepository = new SqlDataProtectionKeyRepository(
            builder.ConnectionString, Path.Combine(projectDirectory, ".data-protection")));
    using var securityServices = services.BuildServiceProvider();
    var protectionProvider = securityServices.GetRequiredService<IDataProtectionProvider>();
    _ = protectionProvider.CreateProtector("HRMS.DatabaseSetup.SecurityProbe.v1").Protect("ok");

    var configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:HRMS"] = builder.ConnectionString })
        .Build();
    var rotation = new DataProtectionKeyRotationInitializer(
        configuration,
        securityServices.GetRequiredService<IKeyManager>(),
        NullLogger<DataProtectionKeyRotationInitializer>.Instance);
    await rotation.InitializeAsync(CancellationToken.None);

    var identityKeys = new IdentityBlindIndexKeyProvider(builder.ConnectionString, protectionProvider, projectDirectory).GetKey();
    System.Security.Cryptography.CryptographicOperations.ZeroMemory(identityKeys);
    Console.WriteLine("Shared Data Protection and identity-key material initialized.");
}

await using var summaryCommand = new SqlCommand(@"
SELECT
    (SELECT COUNT(*) FROM dbo.companies) AS company_count,
    (SELECT COUNT(*) FROM dbo.users) AS user_count,
    (SELECT COUNT(*) FROM dbo.modules WHERE deleted_at IS NULL) AS module_count,
    (SELECT COUNT(*) FROM dbo.role_module_permissions) AS permission_count;", connection);
await using var summary = await summaryCommand.ExecuteReaderAsync();
await summary.ReadAsync();

Console.WriteLine();
Console.WriteLine(verifyOnly
    ? "HQ HRMS System Setup verification completed successfully."
    : "HQ HRMS database setup completed successfully.");
Console.WriteLine(
    $"Verified companies={summary.GetInt32(0)}, users={summary.GetInt32(1)}, "
    + $"modules={summary.GetInt32(2)}, permissions={summary.GetInt32(3)}.");

return;

static string? ReadArgument(string[] arguments, string name)
{
    for (var index = 0; index < arguments.Length - 1; index++)
    {
        if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
            return arguments[index + 1];
    }

    return null;
}

static string? ReadUserSecret(string userSecretsId, string key)
{
    var candidates = new List<string>();
    var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    if (!string.IsNullOrWhiteSpace(appData))
        candidates.Add(Path.Combine(appData, "Microsoft", "UserSecrets", userSecretsId, "secrets.json"));

    var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    if (!string.IsNullOrWhiteSpace(profile))
        candidates.Add(Path.Combine(profile, ".microsoft", "usersecrets", userSecretsId, "secrets.json"));

    foreach (var path in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
    {
        if (!File.Exists(path)) continue;

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.TryGetProperty(key, out var flatValue))
            return flatValue.GetString();

        if (document.RootElement.TryGetProperty("ConnectionStrings", out var section)
            && section.TryGetProperty("HRMS", out var nestedValue))
            return nestedValue.GetString();
    }

    return null;
}

static async Task GuardAgainstLegacyStringIdsAsync(SqlConnection connection)
{
    await using var command = new SqlCommand(@"
IF OBJECT_ID(N'dbo.users', N'U') IS NULL
    SELECT CAST(NULL AS sysname);
ELSE
    SELECT TYPE_NAME(system_type_id)
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.users') AND name = N'id';", connection);

    var type = (await command.ExecuteScalarAsync()) as string;
    if (type is not null && !string.Equals(type, "bigint", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            "This database still uses legacy text IDs. Back it up, then run "
            + "Database/001_ConvertStringIdsToBigInt.sql explicitly before running setup again.");
    }
}
