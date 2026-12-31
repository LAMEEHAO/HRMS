#!/usr/bin/env bash
set -euo pipefail

project_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$project_dir"

if [[ -f .env ]]; then
    set -a
    # shellcheck disable=SC1091
    source .env
    set +a
fi

# The default mode targets the same existing SQL Server configured for the web
# application through ASP.NET user secrets (or ConnectionStrings__HRMS). Docker
# remains available explicitly for teammates who want an isolated local server.
if [[ "${1:-}" != "--docker" ]]; then
    if [[ -n "${1:-}" && "${1:-}" != "--existing" ]]; then
        echo "Usage: ./scripts/setup-database.sh [--existing|--docker]" >&2
        exit 2
    fi

    echo "Using the HRMS connection from ASP.NET user secrets or ConnectionStrings__HRMS."
    dotnet run \
        --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj \
        -- \
        --project-dir "$project_dir"

    echo
    echo "Database setup is complete. Start the website with:"
    echo "dotnet run"
    exit 0
fi

: "${MSSQL_SA_PASSWORD:?Docker mode requires MSSQL_SA_PASSWORD or a .env copied from .env.example.}"

if ! command -v docker >/dev/null 2>&1; then
    echo "Docker was not found. Install Docker Desktop or run setup without --docker to use your configured SQL Server." >&2
    exit 1
fi

sql_container="${HRMS_SQL_CONTAINER:-hqhrms-sqlserver}"
database_name="${HRMS_DATABASE:-HRMS}"

if [[ ! "$database_name" =~ ^[A-Za-z0-9_]+$ ]]; then
    echo "HRMS_DATABASE may contain only letters, numbers, and underscores." >&2
    exit 1
fi

if ! docker inspect "$sql_container" >/dev/null 2>&1; then
    docker compose up -d sqlserver
elif [[ "$(docker inspect -f '{{.State.Running}}' "$sql_container")" != "true" ]]; then
    docker start "$sql_container" >/dev/null
fi

sqlcmd=(docker exec -i "$sql_container" /opt/mssql-tools18/bin/sqlcmd
    -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b)

echo "Waiting for SQL Server container '$sql_container'..."
for attempt in {1..60}; do
    if docker exec "$sql_container" /opt/mssql-tools18/bin/sqlcmd \
        -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b -Q "SELECT 1" \
        >/dev/null 2>&1; then
        break
    fi
    if [[ "$attempt" == 60 ]]; then
        echo "SQL Server did not become ready in time." >&2
        exit 1
    fi
    sleep 2
done

"${sqlcmd[@]}" -Q "IF DB_ID(N'$database_name') IS NULL CREATE DATABASE [$database_name];"

run_sql_file() {
    local file="$1"
    echo "Applying $file"
    "${sqlcmd[@]}" -d "$database_name" < "$file"
}

# First convert any legacy installation, then fill missing schema, rerun the
# repeatable converter for sequence/counter reconciliation, and seed only when empty.
run_sql_file Database/001_ConvertStringIdsToBigInt.sql
run_sql_file Database/002_BaselineSchema.sql
run_sql_file Database/AuthenticationSupport.sql
run_sql_file Database/CompanyMasterSupport.sql
run_sql_file Database/BranchSiteSupport.sql
run_sql_file Database/DepartmentSupport.sql
run_sql_file Database/PositionSupport.sql
run_sql_file Database/JobGradeSupport.sql
run_sql_file Database/ReferenceDataSupport.sql
run_sql_file Database/001_ConvertStringIdsToBigInt.sql
run_sql_file Database/003_DevelopmentSeed.sql
run_sql_file Database/AuthenticationSupport.sql
run_sql_file Database/CompanyMasterSupport.sql
run_sql_file Database/BranchSiteSupport.sql
run_sql_file Database/DepartmentSupport.sql
run_sql_file Database/PositionSupport.sql
run_sql_file Database/JobGradeSupport.sql
run_sql_file Database/ReferenceDataSupport.sql
run_sql_file Database/005_ModuleSetup.sql
run_sql_file Database/006_NavigationPermissions.sql
run_sql_file Database/008_AccessMatrixDefaults.sql
run_sql_file Database/009_SystemParameterSetup.sql
run_sql_file Database/011_CompanyContext.sql
run_sql_file Database/013_CompanyScopedSystemSetup.sql
run_sql_file Database/015_GlobalWorkspace.sql
run_sql_file Database/017_WorkspaceScopeBoundaries.sql
run_sql_file Database/019_SystemParameterInheritance.sql
run_sql_file Database/021_SystemAdministrationAndCompanyContext.sql
run_sql_file Database/023_CustomRolesAndSeedCleanup.sql
run_sql_file Database/025_EmployeeLifecycle.sql
run_sql_file Database/027_RecruitmentConversion.sql
run_sql_file Database/029_CompleteDemoCleanup.sql
run_sql_file Database/031_AddEmployeeModule.sql
run_sql_file Database/033_RemoveEmployeeProfileSection.sql
run_sql_file Database/035_EmployeeListSensitive.sql
run_sql_file Database/037_DefaultNewUserPassword.sql
run_sql_file Database/039_ConsolidateEmploymentManagement.sql
run_sql_file Database/041_ConsolidateEmployeeExit.sql
run_sql_file Database/043_FlattenEmployeeManagementMenu.sql
run_sql_file Database/045_RemoveRetiredModuleAccess.sql
run_sql_file Database/047_SharedDataProtectionKeys.sql
run_sql_file Database/049_SharedFormSubmissionTokens.sql
run_sql_file Database/051_AssetManagement.sql
run_sql_file Database/053_ConsolidateRecruitmentMenu.sql
run_sql_file Database/055_RecruitmentWorkflow.sql
run_sql_file Database/057_RecruitmentReferences.sql
run_sql_file Database/059_RecruitmentNavigation.sql
run_sql_file Database/061_RecruitmentHardening.sql
run_sql_file Database/063_RecruitmentWelcomeCompatibility.sql
run_sql_file Database/065_RecruitmentPasswordTokenMapping.sql
run_sql_file Database/067_RecruitmentManagerAccess.sql
run_sql_file Database/069_RecruitmentToolsNavigation.sql
run_sql_file Database/071_RequisitionApprovalFlow.sql
run_sql_file Database/073_RemoveRedundantRecruitmentPages.sql
run_sql_file Database/075_RequisitionVacancyPhaseOne.sql
run_sql_file Database/077_CrossCompanyRequisitionRequesters.sql
run_sql_file Database/079_RecruitmentApplicationScreening.sql
run_sql_file Database/081_RecruitmentEmployeeFillUp.sql
run_sql_file Database/083_RecruitmentSharedDocumentStorage.sql
run_sql_file Database/085_RetireSystemNameParameter.sql
run_sql_file Database/087_DistinctAssetManagementIcon.sql
run_sql_file Database/099_JobOfferApprovalWorkflow.sql
run_sql_file Database/101_OnboardingStagesAndTemplates.sql
run_sql_file Database/103_RecruitmentFormFieldsSetup.sql
run_sql_file Database/105_ThreeStepPreHireAndOnboardingWorkflow.sql
run_sql_file Database/107_ModuleActionsAndPermissionsSchema.sql
run_sql_file Database/109_StageModulesAndSetupHubModules.sql
run_sql_file Database/111_MigrateRecruitmentPermissions.sql
run_sql_file Database/113_RetireCombinedRecruitmentModules.sql
run_sql_file Database/116_CompanyCareerSettingsAndVacancyPublicFields.sql
run_sql_file Database/117_CareerPageSetupModule.sql
run_sql_file Database/118_SplitMyInterviewsAndInterviewsModules.sql
run_sql_file Database/119_RequisitionTwoStepUserGroupApproval.sql
run_sql_file Database/120_InterviewOneStepUserGroupApproval.sql
run_sql_file Database/121_OfferApprovalDepartmentRouting.sql
run_sql_file Database/122_RetireOnboarding.sql
run_sql_file Database/133_RecruitmentFormVersioning.sql
run_sql_file Database/189_UserLanguagePreference.sql
run_sql_file Database/190_EmailTemplateLanguages.sql
run_sql_file Database/195_EmailTemplateImages.sql
run_sql_file Database/208_UseEmployeeListCreatePermission.sql
run_sql_file Database/209_Communications.sql
run_sql_file Database/210_OfferLetterPdfAndTemplates.sql
run_sql_file Database/211_CommunicationAudienceAndAcknowledgements.sql
run_sql_file Database/233_AnnouncementIndividualRecipients.sql
run_sql_file Database/212_AppraisalResultRelease.sql
run_sql_file Database/213_AppraisalCycleManagers.sql
run_sql_file Database/214_CompanyAppearance.sql
run_sql_file Database/215_CalculationGuideModule.sql
run_sql_file Database/216_MoveCalculationGuideToHrAudit.sql
run_sql_file Database/214_EnableMyStatutorySelfEdit.sql
run_sql_file Database/217_RetireGlobalPalettePermission.sql
run_sql_file Database/219_RemoveEisRegistrationNumber.sql
run_sql_file Database/221_SplitIcAndPassport.sql
run_sql_file Database/223_AssetNavigationSections.sql
run_sql_file Database/224_DirectEmployeeExit.sql
run_sql_file Database/225_ScheduledEmployeeAssignments.sql
run_sql_file Database/226_PayrollClaimCarryOverUniqueness.sql
run_sql_file Database/228_OrganizeLeaveNavigation.sql
run_sql_file Database/229_OrganizePayslipClaimsNavigation.sql
run_sql_file Database/Leave/234_LeaveCancellation.sql
run_sql_file Database/004_VerifyDatabase.sql
run_sql_file Database/007_VerifyItSetup.sql
run_sql_file Database/010_VerifySystemSetup.sql
run_sql_file Database/012_VerifyCompanyContext.sql
run_sql_file Database/014_VerifyCompanyScopedSystemSetup.sql
run_sql_file Database/016_VerifyGlobalWorkspace.sql
run_sql_file Database/018_VerifyWorkspaceScopeBoundaries.sql
run_sql_file Database/020_VerifySystemParameterInheritance.sql
run_sql_file Database/022_VerifySystemAdministrationAndCompanyContext.sql
run_sql_file Database/024_VerifyCustomRolesAndSeedCleanup.sql
run_sql_file Database/026_VerifyEmployeeLifecycle.sql
run_sql_file Database/028_VerifyRecruitmentConversion.sql
run_sql_file Database/030_VerifyDemoCleanup.sql
run_sql_file Database/032_VerifyAddEmployeeModule.sql
run_sql_file Database/034_VerifyRemoveEmployeeProfileSection.sql
run_sql_file Database/036_VerifyEmployeeListSensitive.sql
run_sql_file Database/038_VerifyDefaultNewUserPassword.sql
run_sql_file Database/040_VerifyConsolidateEmploymentManagement.sql
run_sql_file Database/042_VerifyConsolidateEmployeeExit.sql
run_sql_file Database/044_VerifyFlattenEmployeeManagementMenu.sql
run_sql_file Database/046_VerifyModuleAccessAlignment.sql
run_sql_file Database/048_VerifySharedDataProtectionKeys.sql
run_sql_file Database/050_VerifySharedFormSubmissionTokens.sql
run_sql_file Database/052_VerifyAssetManagement.sql
run_sql_file Database/054_VerifyConsolidateRecruitmentMenu.sql
run_sql_file Database/056_VerifyRecruitmentWorkflow.sql
run_sql_file Database/058_VerifyRecruitmentReferences.sql
run_sql_file Database/060_VerifyRecruitmentNavigation.sql
run_sql_file Database/062_VerifyRecruitmentHardening.sql
run_sql_file Database/064_VerifyRecruitmentWelcomeCompatibility.sql
run_sql_file Database/066_VerifyRecruitmentPasswordTokenMapping.sql
run_sql_file Database/068_VerifyRecruitmentManagerAccess.sql
run_sql_file Database/070_VerifyRecruitmentToolsNavigation.sql
run_sql_file Database/072_VerifyRequisitionApprovalFlow.sql
run_sql_file Database/074_VerifyRemoveRedundantRecruitmentPages.sql
run_sql_file Database/076_VerifyRequisitionVacancyPhaseOne.sql
run_sql_file Database/078_VerifyCrossCompanyRequisitionRequesters.sql
run_sql_file Database/080_VerifyRecruitmentApplicationScreening.sql
run_sql_file Database/082_VerifyRecruitmentEmployeeFillUp.sql
run_sql_file Database/084_VerifyRecruitmentSharedDocumentStorage.sql
run_sql_file Database/086_VerifyRetireSystemNameParameter.sql
run_sql_file Database/088_VerifyDistinctAssetManagementIcon.sql
run_sql_file Database/100_VerifyJobOfferApprovalWorkflow.sql
run_sql_file Database/102_VerifyOnboardingStagesAndTemplates.sql
run_sql_file Database/104_VerifyRecruitmentFormFieldsSetup.sql
run_sql_file Database/106_VerifyThreeStepPreHireAndOnboardingWorkflow.sql
run_sql_file Database/108_VerifyModuleActionsAndPermissionsSchema.sql
run_sql_file Database/110_VerifyStageModulesAndSetupHubModules.sql
run_sql_file Database/112_VerifyMigrateRecruitmentPermissions.sql
run_sql_file Database/114_VerifyRetireCombinedRecruitmentModules.sql
run_sql_file Database/116_VerifyCompanyCareerSettingsAndVacancyPublicFields.sql
run_sql_file Database/117_VerifyCareerPageSetupModule.sql
run_sql_file Database/118_VerifySplitMyInterviewsAndInterviewsModules.sql
run_sql_file Database/119_VerifyRequisitionTwoStepUserGroupApproval.sql
run_sql_file Database/120_VerifyInterviewOneStepUserGroupApproval.sql
run_sql_file Database/121_VerifyOfferApprovalDepartmentRouting.sql
run_sql_file Database/122_VerifyRetireOnboarding.sql
run_sql_file Database/134_VerifyRecruitmentFormVersioning.sql
run_sql_file Database/215_VerifyMyStatutorySelfEdit.sql
run_sql_file Database/220_VerifyRemoveEisRegistrationNumber.sql
run_sql_file Database/222_VerifySplitIcAndPassport.sql

port="${MSSQL_PORT:-1434}"
echo
echo "HRMS Docker database setup is complete."
echo "For this terminal, configure the app with:"
echo "export ConnectionStrings__HRMS='Server=localhost,$port;Database=$database_name;User Id=sa;Password=<the password from .env>;Encrypt=True;TrustServerCertificate=True'"
