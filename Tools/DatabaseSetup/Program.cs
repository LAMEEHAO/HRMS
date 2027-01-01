using System.Text.Json;
using System.Text.RegularExpressions;
using HrmsLogin.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

const string UserSecretsId = "lameehao-hrms-personal-development";

var projectDirectory = ReadArgument(args, "--project-dir") ?? Directory.GetCurrentDirectory();
projectDirectory = Path.GetFullPath(projectDirectory);
var kpiLeaveIntegration = args.Contains("--kpi-leave-integration", StringComparer.OrdinalIgnoreCase);
var verifyOnly = args.Contains("--verify-only", StringComparer.OrdinalIgnoreCase);
var recruitmentOnly = args.Contains("--recruitment-only", StringComparer.OrdinalIgnoreCase);
var sharedDocumentsOnly = args.Contains("--shared-documents-only", StringComparer.OrdinalIgnoreCase);
var systemNameRetirementOnly = args.Contains("--system-name-retirement-only", StringComparer.OrdinalIgnoreCase);
var assetIconOnly = args.Contains("--asset-icon-only", StringComparer.OrdinalIgnoreCase);
var notificationsOnly = args.Contains("--notifications-only", StringComparer.OrdinalIgnoreCase);
var recruitmentArchiveOnly = args.Contains("--recruitment-archive-only", StringComparer.OrdinalIgnoreCase);
var interviewOnly = args.Contains("--interview-only", StringComparer.OrdinalIgnoreCase);
var combinedRequisitionOnly = args.Contains("--combined-requisition-only", StringComparer.OrdinalIgnoreCase);
var hrReviewOnly = args.Contains("--hr-review-only", StringComparer.OrdinalIgnoreCase);
if (hrReviewOnly && !verifyOnly && !args.Contains("--approved-hr-review-schema"))
    throw new InvalidOperationException("HR review schema requires explicit approval and --approved-hr-review-schema.");
if (hrReviewOnly && (combinedRequisitionOnly || interviewOnly || recruitmentOnly || sharedDocumentsOnly || systemNameRetirementOnly || assetIconOnly || notificationsOnly || recruitmentArchiveOnly))
    throw new InvalidOperationException("HR review setup must run on its own.");
if (combinedRequisitionOnly && !args.Contains("--verify-only") && !args.Contains("--approved-combined-requisition-schema"))
    throw new InvalidOperationException("Combined requisition schema requires explicit approval and --approved-combined-requisition-schema.");
if (combinedRequisitionOnly && (interviewOnly || recruitmentOnly || sharedDocumentsOnly || systemNameRetirementOnly || assetIconOnly || notificationsOnly || recruitmentArchiveOnly))
    throw new InvalidOperationException("Combined requisition setup must run on its own.");
var rehearsal = args.Contains("--rehearse", StringComparer.OrdinalIgnoreCase);
if (interviewOnly && (recruitmentOnly || sharedDocumentsOnly || systemNameRetirementOnly || assetIconOnly || notificationsOnly || recruitmentArchiveOnly))
    throw new InvalidOperationException("Interview setup must run on its own.");
if (interviewOnly && !verifyOnly && !args.Contains("--approved-interview-schema", StringComparer.OrdinalIgnoreCase))
    throw new InvalidOperationException("Interview schema changes require explicit approval and --approved-interview-schema.");
if ((notificationsOnly && recruitmentArchiveOnly) || ((notificationsOnly || recruitmentArchiveOnly) && (recruitmentOnly || sharedDocumentsOnly || systemNameRetirementOnly || assetIconOnly)))
    throw new InvalidOperationException("Notification/archive setup must not be combined with another scoped setup option.");

var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__HRMS")
    ?? ReadUserSecret(UserSecretsId, "ConnectionStrings:HRMS")
    ?? throw new InvalidOperationException(
        "ConnectionStrings:HRMS is not configured. Run the dotnet user-secrets command shown in README.md, "
        + "or set the ConnectionStrings__HRMS environment variable, and try again.");

var builder = new SqlConnectionStringBuilder(connectionString);
if (builder.DataSource != "127.0.0.1,14345" || builder.InitialCatalog != "HRMS"
    || !string.IsNullOrEmpty(builder.FailoverPartner) || !string.IsNullOrEmpty(builder.AttachDBFilename))
    throw new InvalidOperationException("This personal setup requires the Docker database at 127.0.0.1:14345.");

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
setupScripts = setupScripts.Append("Database/085_RetireSystemNameParameter.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/086_VerifyRetireSystemNameParameter.sql").ToArray();
setupScripts = setupScripts.Append("Database/087_DistinctAssetManagementIcon.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/088_VerifyDistinctAssetManagementIcon.sql").ToArray();
setupScripts = setupScripts.Append("Database/089_Notifications.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/090_VerifyNotifications.sql").ToArray();
setupScripts = setupScripts.Append("Database/091_RecruitmentArchiveAndEmailReuse.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/092_VerifyRecruitmentArchiveAndEmailReuse.sql").ToArray();
setupScripts = setupScripts.Append("Database/099_JobOfferApprovalWorkflow.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/100_VerifyJobOfferApprovalWorkflow.sql").ToArray();
setupScripts = setupScripts.Append("Database/101_OnboardingStagesAndTemplates.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/102_VerifyOnboardingStagesAndTemplates.sql").ToArray();
setupScripts = setupScripts.Append("Database/103_RecruitmentFormFieldsSetup.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/104_VerifyRecruitmentFormFieldsSetup.sql").ToArray();
setupScripts = setupScripts.Append("Database/105_ThreeStepPreHireAndOnboardingWorkflow.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/106_VerifyThreeStepPreHireAndOnboardingWorkflow.sql").ToArray();
setupScripts = setupScripts.Append("Database/107_ModuleActionsAndPermissionsSchema.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/108_VerifyModuleActionsAndPermissionsSchema.sql").ToArray();
setupScripts = setupScripts.Append("Database/109_StageModulesAndSetupHubModules.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/110_VerifyStageModulesAndSetupHubModules.sql").ToArray();
setupScripts = setupScripts.Append("Database/111_MigrateRecruitmentPermissions.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/112_VerifyMigrateRecruitmentPermissions.sql").ToArray();
setupScripts = setupScripts.Append("Database/113_RetireCombinedRecruitmentModules.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/114_VerifyRetireCombinedRecruitmentModules.sql").ToArray();
setupScripts = setupScripts.Append("Database/116_CompanyCareerSettingsAndVacancyPublicFields.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/116_VerifyCompanyCareerSettingsAndVacancyPublicFields.sql").ToArray();
setupScripts = setupScripts.Append("Database/117_CareerPageSetupModule.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/117_VerifyCareerPageSetupModule.sql").ToArray();
setupScripts = setupScripts.Append("Database/118_SplitMyInterviewsAndInterviewsModules.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/118_VerifySplitMyInterviewsAndInterviewsModules.sql").ToArray();
setupScripts = setupScripts.Append("Database/119_RequisitionTwoStepUserGroupApproval.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/119_VerifyRequisitionTwoStepUserGroupApproval.sql").ToArray();
setupScripts = setupScripts.Append("Database/120_InterviewOneStepUserGroupApproval.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/120_VerifyInterviewOneStepUserGroupApproval.sql").ToArray();
setupScripts = setupScripts.Append("Database/121_OfferApprovalDepartmentRouting.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/121_VerifyOfferApprovalDepartmentRouting.sql").ToArray();
setupScripts = setupScripts.Append("Database/122_RetireOnboarding.sql").Append("Database/133_RecruitmentFormVersioning.sql").Append("Database/181_RecruitmentFillUpSyncExtensions.sql").Append("Database/183_RestoreVacancyApprovalCapability.sql").Append("Database/185_OfferLetterTemplatesModule.sql").Append("Database/189_UserLanguagePreference.sql").Append("Database/190_EmailTemplateLanguages.sql").Append("Database/187_RecruitmentRestrictedRolesModule.sql").Append("Database/190_RelocateOnboardingUserGroupsAndEmailDeliveryToSystemSetup.sql").Append("Database/195_EmailTemplateImages.sql").ToArray();
setupScripts = setupScripts.Append("Database/208_UseEmployeeListCreatePermission.sql").Append("Database/209_Communications.sql").Append("Database/210_OfferLetterPdfAndTemplates.sql").Append("Database/211_CommunicationAudienceAndAcknowledgements.sql").Append("Database/212_AppraisalResultRelease.sql").Append("Database/213_AppraisalCycleManagers.sql").Append("Database/214_CompanyAppearance.sql").Append("Database/215_CalculationGuideModule.sql").Append("Database/216_MoveCalculationGuideToHrAudit.sql").Append("Database/214_EnableMyStatutorySelfEdit.sql").Append("Database/217_RetireGlobalPalettePermission.sql").Append("Database/219_RemoveEisRegistrationNumber.sql").Append("Database/221_SplitIcAndPassport.sql").Append("Database/223_AssetNavigationSections.sql").Append("Database/224_DirectEmployeeExit.sql").Append("Database/225_ScheduledEmployeeAssignments.sql").Append("Database/226_PayrollClaimCarryOverUniqueness.sql").Append("Database/228_OrganizeLeaveNavigation.sql").Append("Database/229_OrganizePayslipClaimsNavigation.sql").Append("Database/233_AnnouncementIndividualRecipients.sql").ToArray();
verificationScripts = verificationScripts.Append("Database/122_VerifyRetireOnboarding.sql").Append("Database/134_VerifyRecruitmentFormVersioning.sql").Append("Database/182_VerifyRecruitmentFillUpSyncExtensions.sql").Append("Database/184_VerifyVacancyApprovalCapability.sql").Append("Database/186_VerifyOfferLetterTemplatesModule.sql").Append("Database/188_VerifyRecruitmentRestrictedRolesModule.sql").Append("Database/191_VerifyRelocateOnboardingUserGroupsAndEmailDeliveryToSystemSetup.sql").Append("Database/215_VerifyMyStatutorySelfEdit.sql").Append("Database/220_VerifyRemoveEisRegistrationNumber.sql").Append("Database/222_VerifySplitIcAndPassport.sql").ToArray();
// Interview changes are deliberately opt-in; normal setup must not deploy them implicitly.
if(interviewOnly)
{
    setupScripts=["Database/093_InterviewScorecards.sql","Database/095_InterviewerAvailabilityAndSelfScheduling.sql"];
    verificationScripts=["Database/094_VerifyInterviewScorecards.sql","Database/096_VerifyInterviewerAvailabilityAndSelfScheduling.sql"];
}
if (combinedRequisitionOnly)
{
    setupScripts = ["Database/097_CombinedRequisitionVacancy.sql"];
    verificationScripts = ["Database/098_VerifyCombinedRequisitionVacancy.sql"];
}
var customScript = ReadArgument(args, "--script");
var scripts = !string.IsNullOrWhiteSpace(customScript)
    ? [customScript]
    : (verifyOnly ? verificationScripts : setupScripts.Concat(verificationScripts));
if (hrReviewOnly && string.IsNullOrWhiteSpace(customScript)) scripts = verifyOnly ? ["Database/100_VerifyRequisitionHrReview.sql"] : ["Database/099_RequisitionHrReview.sql", "Database/100_VerifyRequisitionHrReview.sql"];
if (recruitmentOnly && string.IsNullOrWhiteSpace(customScript)) scripts = scripts.Where(path => int.TryParse(Path.GetFileName(path)[..3], out var number) && number >= 55 && number is not (85 or 86 or 87 or 88 or 89 or 90));
if (sharedDocumentsOnly && string.IsNullOrWhiteSpace(customScript)) scripts = scripts.Where(path => Path.GetFileName(path).StartsWith("083_") || Path.GetFileName(path).StartsWith("084_"));
if (systemNameRetirementOnly && string.IsNullOrWhiteSpace(customScript)) scripts = scripts.Where(path => Path.GetFileName(path).StartsWith("085_") || Path.GetFileName(path).StartsWith("086_"));
if (assetIconOnly && string.IsNullOrWhiteSpace(customScript)) scripts = scripts.Where(path => Path.GetFileName(path).StartsWith("087_") || Path.GetFileName(path).StartsWith("088_"));
if (notificationsOnly && string.IsNullOrWhiteSpace(customScript)) scripts = scripts.Where(path => Path.GetFileName(path).StartsWith("089_") || Path.GetFileName(path).StartsWith("090_"));
if (recruitmentArchiveOnly) scripts = scripts.Where(path => Path.GetFileName(path).StartsWith("091_") || Path.GetFileName(path).StartsWith("092_"));
if (kpiLeaveIntegration)
{
    if (recruitmentOnly || sharedDocumentsOnly || systemNameRetirementOnly || assetIconOnly
        || notificationsOnly || recruitmentArchiveOnly || interviewOnly || combinedRequisitionOnly
        || hrReviewOnly || !string.IsNullOrWhiteSpace(customScript))
        throw new InvalidOperationException("KPI and leave integration must run on its own.");

    string[] integrationVerification =
    [
        "Database/215_VerifyMyStatutorySelfEdit.sql",
        "Database/220_VerifyRemoveEisRegistrationNumber.sql",
        "Database/222_VerifySplitIcAndPassport.sql",
        "Database/218_VerifyKpiLeaveIntegration.sql"
    ];
    string[] integrationSetup =
    [
        "Database/212_AppraisalResultRelease.sql",
        "Database/213_AppraisalCycleManagers.sql",
        "Database/214_CompanyAppearance.sql",
        "Database/215_CalculationGuideModule.sql",
        "Database/216_MoveCalculationGuideToHrAudit.sql",
        "Database/214_EnableMyStatutorySelfEdit.sql",
        "Database/217_RetireGlobalPalettePermission.sql",
        "Database/219_RemoveEisRegistrationNumber.sql",
        "Database/221_SplitIcAndPassport.sql",
        "Database/Leave/181_LeaveCarryForwardElections.sql",
        "Database/Leave/StoredProcedures/Leave/EntitledLeavesCalcRules.sql",
        "Database/Leave/StoredProcedures/Leave/03_LeaveBalanceProcedures.sql"
    ];
    scripts = verifyOnly ? integrationVerification : integrationSetup.Concat(integrationVerification);
}
if (rehearsal && !kpiLeaveIntegration && !recruitmentOnly && !sharedDocumentsOnly && !systemNameRetirementOnly && !assetIconOnly && !notificationsOnly && !recruitmentArchiveOnly && !interviewOnly && !combinedRequisitionOnly && !hrReviewOnly && string.IsNullOrWhiteSpace(customScript))
    throw new InvalidOperationException("Rehearsal requires a scoped setup option.");
await using var rehearsalTransaction = rehearsal || kpiLeaveIntegration || systemNameRetirementOnly || assetIconOnly || notificationsOnly || recruitmentArchiveOnly || interviewOnly || combinedRequisitionOnly || hrReviewOnly ? (SqlTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable) : null;
if (hrReviewOnly && !verifyOnly)
{
    await using var approve = new SqlCommand("EXEC sys.sp_set_session_context @key=N'HRMS_HrReviewApproved',@value=1", connection, rehearsalTransaction);
    await approve.ExecuteNonQueryAsync();
}
if(interviewOnly&&!verifyOnly)
{
    await using var approve=new SqlCommand("EXEC sys.sp_set_session_context @key=N'HRMS_InterviewSchemaApproved',@value=1",connection,rehearsalTransaction);
    await approve.ExecuteNonQueryAsync();
}
if (combinedRequisitionOnly && !verifyOnly)
{
    await using var approve = new SqlCommand("EXEC sys.sp_set_session_context @key=N'HRMS_CombinedRequisitionApproved',@value=1", connection, rehearsalTransaction);
    await approve.ExecuteNonQueryAsync();
}
var protectedSettings = systemNameRetirementOnly
    ? await CaptureRetirementProtectedRowsAsync(connection, rehearsalTransaction!) : null;
var archiveProtectedRows = recruitmentArchiveOnly || interviewOnly || combinedRequisitionOnly || hrReviewOnly
    ? await CaptureArchiveProtectedRowsAsync(connection, rehearsalTransaction!) : null;
if(interviewOnly || hrReviewOnly)
{
    // Preserve every original column and row in the additional workflow dependencies.
    // New reference values may be inserted, but existing reference values cannot change.
    foreach(var table in interviewOnly ? new[]{"application_interviewers","reference_values"} : new[]{"reference_values","requisition_vacancy_drafts"})
    {
        await using var metadata=new SqlCommand("SELECT name FROM sys.columns WHERE object_id=OBJECT_ID(@table) ORDER BY column_id",connection,rehearsalTransaction);
        metadata.Parameters.AddWithValue("@table","dbo."+table);
        var names=new List<string>();await using(var rows=await metadata.ExecuteReaderAsync())while(await rows.ReadAsync())names.Add("["+rows.GetString(0).Replace("]","]]")+"]");
        if(names.Count==0)throw new InvalidOperationException("Missing workflow dependency: "+table);
        var keyColumn = table == "requisition_vacancy_drafts" ? "requisition_id" : "id";
        await using var maximum=new SqlCommand($"SELECT COALESCE(MAX([{keyColumn}]),0) FROM dbo.[{table}]",connection,rehearsalTransaction);
        var max=Convert.ToInt64(await maximum.ExecuteScalarAsync());
        var query=$"SELECT {string.Join(',',names)} FROM dbo.[{table}] WHERE [{keyColumn}]<={max} ORDER BY [{keyColumn}] FOR JSON PATH,INCLUDE_NULL_VALUES";
        archiveProtectedRows!.Add((query,await HashRowsAsync(connection,rehearsalTransaction!,query)));
    }
}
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

if (protectedSettings is not null)
{
    var after = await CaptureRetirementProtectedRowsAsync(connection, rehearsalTransaction!);
    if (!protectedSettings.SequenceEqual(after))
        throw new InvalidOperationException("Retirement changed company data, other settings, or historical branding values; rolling back.");
    Console.WriteLine("Verified company records, unrelated parameters, and historical System Name values are unchanged.");
}
if (archiveProtectedRows is not null)
{
    foreach (var snapshot in archiveProtectedRows)
        if (snapshot.Hash != await HashRowsAsync(connection, rehearsalTransaction!, snapshot.Query))
            throw new InvalidOperationException("Migration changed existing recruitment, document, employee, account or permission data; rolling back.");
    Console.WriteLine($"Verified all original columns/rows in {archiveProtectedRows.Count} recruitment and dependent tables are unchanged (values not logged).");
}
if (hrReviewOnly)
{
    await using var routingStatus = new SqlCommand("SELECT (SELECT COUNT(*) FROM dbo.requisition_hr_rules WHERE is_active=1 AND deleted_at IS NULL), (SELECT COUNT(*) FROM dbo.requisition_hr_routes)", connection, rehearsalTransaction);
    await using var routingRows = await routingStatus.ExecuteReaderAsync();
    await routingRows.ReadAsync();
    Console.WriteLine($"HR routing active rules={routingRows.GetInt32(0)}, new workflow requests={routingRows.GetInt32(1)}.");
}
if (rehearsalTransaction is not null)
{
    if (rehearsal)
    {
        await rehearsalTransaction.RollbackAsync();
        Console.WriteLine("Scoped rehearsal verified and rolled back; no database changes retained.");
    }
    else await rehearsalTransaction.CommitAsync();
}

if (!verifyOnly && !kpiLeaveIntegration && !recruitmentOnly && !sharedDocumentsOnly && !systemNameRetirementOnly && !assetIconOnly && !notificationsOnly && !recruitmentArchiveOnly && !interviewOnly && !combinedRequisitionOnly && !hrReviewOnly)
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
    ? "HRMS System Setup verification completed successfully."
    : "HRMS database setup completed successfully.");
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

static async Task<List<(string Query,string Hash)>> CaptureArchiveProtectedRowsAsync(SqlConnection connection,SqlTransaction transaction)
{
    var result=new List<(string Query,string Hash)>();
    foreach(var table in new[]{"job_requisitions","job_requisition_approvals","job_vacancies","job_postings","job_applications","applicant_personal_details",
        "applicant_documents","applicant_fill_up_forms","application_interviews","interview_feedback","job_offers","onboarding_cases","onboarding_tasks",
        "employees","users","role_module_permissions"})
    {
        await using var columns=new SqlCommand("SELECT name FROM sys.columns WHERE object_id=OBJECT_ID(@table) ORDER BY column_id",connection,transaction);
        columns.Parameters.AddWithValue("@table","dbo."+table);
        var names=new List<string>();await using(var reader=await columns.ExecuteReaderAsync())while(await reader.ReadAsync())names.Add("["+reader.GetString(0).Replace("]","]]")+"]");
        if(names.Count==0)throw new InvalidOperationException("Protected archive dependency table is missing: "+table);
        var query=$"SELECT {string.Join(',',names)} FROM dbo.[{table}] ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES";
        result.Add((query,await HashRowsAsync(connection,transaction,query)));
    }
    return result;
}
static async Task<string> HashRowsAsync(SqlConnection connection,SqlTransaction transaction,string query)
{
    await using var command=new SqlCommand(query,connection,transaction);
    await using var reader=await command.ExecuteReaderAsync();var json=new System.Text.StringBuilder();
    while(await reader.ReadAsync())json.Append(reader.GetString(0));
    return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json.ToString())));
}

static async Task<string[]> CaptureRetirementProtectedRowsAsync(SqlConnection connection, SqlTransaction transaction)
{
    // Compare internally, never log parameter values (some settings contain sensitive data).
    var queries = new[]
    {
        "SELECT * FROM dbo.companies ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES",
        "SELECT * FROM dbo.system_settings WHERE setting_key <> 'parameter.system_name' ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES",
        "SELECT id, company_id, setting_key, value_json, description, is_sensitive, is_override, created_at, created_by, updated_by FROM dbo.system_settings WHERE setting_key = 'parameter.system_name' ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES"
    };
    var snapshots = new List<string>();
    foreach (var query in queries)
    {
        await using var command = new SqlCommand(query, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync();
        var snapshot = new System.Text.StringBuilder();
        while (await reader.ReadAsync()) snapshot.Append(reader.GetString(0));
        snapshots.Add(snapshot.ToString());
    }
    return snapshots.ToArray();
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
