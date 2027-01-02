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

if [[ "${1:-}" != "--docker" || "${HRMS_SQL_CONTAINER:-}" != "lameehao-hrms-sqlserver" || "${MSSQL_PORT:-}" != "14345" ]]; then
    echo "Personal setup requires --docker and the dedicated container and port in .env." >&2
    exit 2
fi

: "${MSSQL_SA_PASSWORD:?Run python3 scripts/configure-personal-docker.py to create local credentials.}"

if ! command -v docker >/dev/null 2>&1; then
    echo "Docker was not found. Start Docker Desktop to use the personal SQL Server container." >&2
    exit 1
fi

sql_container="${HRMS_SQL_CONTAINER:-hqhrms-sqlserver}"
database_name="${HRMS_DATABASE:-HRMS}"

if [[ "$database_name" != "HRMS" ]]; then
    echo "The personal Docker database must be named HRMS." >&2
    exit 1
fi

if ! docker inspect "$sql_container" >/dev/null 2>&1; then
    docker compose up -d sqlserver
elif [[ "$(docker inspect -f '{{.State.Running}}' "$sql_container")" != "true" ]]; then
    docker start "$sql_container" >/dev/null
fi

sqlcmd=(docker exec -i "$sql_container" /opt/mssql-tools18/bin/sqlcmd
    -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b -I)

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

initialized=$("${sqlcmd[@]}" -d "$database_name" -h -1 -W -Q "
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.hrms_setup_versions',N'U') IS NULL SELECT 0;
ELSE EXEC(N'SELECT COUNT(*) FROM dbo.hrms_setup_versions WHERE version_key=''PERSONAL_DOCKER_V1'';');")
run_sql_file() {
    local file="$1"
    echo "Applying $file"
    "${sqlcmd[@]}" -d "$database_name" < "$file"
}

run_approved_sql() {
    local approval="$1" file="$2"
    { printf "EXEC sys.sp_set_session_context @key=N'%s', @value=1;\nGO\n" "$approval"; cat "$file"; } |
        "${sqlcmd[@]}" -d "$database_name"
}

complete_personal_schema() {
    run_sql_file Database/PersonalDemoAccessCompatibility.sql
    run_sql_file Database/Accounting/AccountingModuleSetup.sql
    run_sql_file Database/Accounting/AccountingV2.sql
    run_sql_file Database/PersonalDemoAccountingAccess.sql
    run_sql_file Database/228_OrganizeLeaveNavigation.sql
    local interview_schema
    interview_schema=$("${sqlcmd[@]}" -d "$database_name" -h -1 -W -Q "
SET NOCOUNT ON;
SELECT COUNT(*) FROM dbo.hrms_setup_versions WHERE version_key='PERSONAL_INTERVIEW_SCHEMA_V1';")
    if [[ "$interview_schema" == "0" ]]; then
        run_approved_sql HRMS_InterviewSchemaApproved Database/093_InterviewScorecards.sql
        run_approved_sql HRMS_InterviewSchemaApproved Database/095_InterviewerAvailabilityAndSelfScheduling.sql
        "${sqlcmd[@]}" -d "$database_name" -Q "
INSERT dbo.hrms_setup_versions(version_key) VALUES ('PERSONAL_INTERVIEW_SCHEMA_V1');"
    fi
    run_approved_sql PersonalLearningSchemaOnly Database/147_LmsEnhancements.sql
    run_approved_sql PersonalLearningSchemaOnly Database/149_LmsCycleAndTimerEnhancements.sql
    run_sql_file Database/196_LmsVersioningQuizShuffleAndDates.sql
    run_approved_sql PersonalLearningSchemaOnly Database/197_LearningAssignUsersModule.sql
    run_sql_file Database/200_LmsDraftPreAssignments.sql
    run_sql_file Database/202_LmsVersionMetadataSnapshot.sql
    run_sql_file Database/204_LmsDraftPlannedAudience.sql
    run_approved_sql ApproveMergedBranchSetup Database/Leave/179_MergedLeaveAccountingCompatibility.sql
    run_sql_file Database/Leave/143_LeaveAccrualTransactions.sql
    run_sql_file Database/Leave/StoredProcedures/Leave/03_LeaveBalanceProcedures.sql
    run_approved_sql ApproveFeedbackReviews Database/177_FeedbackReviews.sql
    run_approved_sql ApprovePayrollSettingsAndLoginHardening Database/Payroll/173_PayrollSettingsAndLoginHardening.sql
    run_approved_sql ApprovePayrollAge60EpfSettings Database/Payroll/139_PayrollAge60EpfSettings.sql
    run_approved_sql PersonalPayrollSchemaOnly Database/Payroll/047_PayrollCalculationEnhancements.sql
    run_sql_file Database/Payroll/119_ApprovalFlowLeaveOvertimeBonus.sql
    run_sql_file Database/Payroll/135_GeneralPayrollItems.sql
    run_sql_file Database/PersonalDemoPayrollCompatibility.sql
    run_sql_file Database/120_SplitApprovalSetuppages.sql
    run_sql_file Database/PersonalDemoPayslipClaimsNavigation.sql
    run_sql_file Database/229_OrganizePayslipClaimsNavigation.sql
    run_sql_file Database/232_CombineAssignedReviewNavigation.sql
    run_sql_file Database/Payroll/209_EaStatements.sql
    run_approved_sql PersonalPayrollSchemaOnly Database/Payroll/092_BranchEpfShifts.sql
    run_sql_file Database/PersonalDemoPcbSchema.sql
    run_sql_file Database/Payroll/TabungHaji.sql
    run_sql_file Database/Payroll/EpfSchedule.sql
    {
        printf 'SET XACT_ABORT ON; BEGIN TRANSACTION;\n'
        printf "IF OBJECT_ID(N'dbo.ContributionSchedules', N'U') IS NULL BEGIN\n"
        cat Database/ContributionSchedules.sql
        printf '\nEND; COMMIT;\n'
    } | "${sqlcmd[@]}" -d "$database_name"
}

if [[ "$initialized" == "1" ]]; then
    complete_personal_schema
    echo "Personal Docker database is ready. Start the app with dotnet run."
    exit 0
fi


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
demo_hash="$(cat .personal-seed-password-hash)"
if [[ ! "$demo_hash" =~ ^[A-Za-z0-9+/]+={0,2}$ ]]; then
    echo "The personal demo password hash is missing or invalid." >&2
    exit 1
fi
sed "s|__DEMO_PASSWORD_HASH__|$demo_hash|" Database/PersonalDemoSeed.sql | "${sqlcmd[@]}" -d "$database_name"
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
legacy_roles=$("${sqlcmd[@]}" -d "$database_name" -h -1 -W -Q "SET NOCOUNT ON; SELECT IIF(COL_LENGTH('dbo.roles','is_cross_company') IS NULL,0,1);")
if [[ "$legacy_roles" == "1" ]]; then
    run_sql_file Database/015_GlobalWorkspace.sql
    run_sql_file Database/017_WorkspaceScopeBoundaries.sql
    run_sql_file Database/019_SystemParameterInheritance.sql
    run_sql_file Database/021_SystemAdministrationAndCompanyContext.sql
fi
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
run_sql_file Database/091_RecruitmentArchiveAndEmailReuse.sql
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
run_approved_sql ApprovePersonalTeamNavigation Database/192_PersonalTeamNavigation.sql
# Personal startup uses company authorization. Apply its prerequisites to this container.
run_sql_file Database/089_Notifications.sql

"${sqlcmd[@]}" -d "$database_name" -Q "
INSERT dbo.user_company_access(user_id, company_id, is_default, valid_from)
SELECT u.id,c.id,1,'2020-01-01'
FROM dbo.users u CROSS JOIN dbo.companies c
WHERE u.email='developer@hrms.example.invalid' AND c.company_code='PERSONAL_DEMO'
AND NOT EXISTS(SELECT 1 FROM dbo.user_company_access a WHERE a.user_id=u.id AND a.company_id=c.id);"
run_approved_sql ApproveSystemEmailTemplates Database/123_SystemEmailTemplates.sql
run_approved_sql ApproveCompanyScopedAuthorization Database/135_CompanyScopedAuthorization.sql
run_approved_sql ApproveCompanyEmailTemplates Database/137_CompanyEmailTemplates.sql

run_approved_sql ApproveProfileDisplayName Database/127_ProfileDisplayName.sql
run_sql_file Database/181_RecruitmentFillUpSyncExtensions.sql
# The personal login needs the login-only column from payroll hardening.
"${sqlcmd[@]}" -d "$database_name" -Q "
IF COL_LENGTH(N'dbo.users', N'login_failure_locked_until') IS NULL
    ALTER TABLE dbo.users ADD login_failure_locked_until datetimeoffset(7) NULL;"
"${sqlcmd[@]}" -d "$database_name" -Q "
UPDATE dbo.users SET updated_at=created_at,display_name=N'Demo Developer'
 WHERE email='developer@hrms.example.invalid' AND updated_at IS NULL;
UPDATE dbo.roles SET updated_at=created_at WHERE updated_at IS NULL;
UPDATE dbo.companies SET updated_at=created_at WHERE company_code='PERSONAL_DEMO' AND updated_at IS NULL;
UPDATE dbo.employees SET updated_at=created_at WHERE employee_no IN ('DEMO-001','DEMO-002') AND updated_at IS NULL;"
run_sql_file Database/109_MultilevalApproval.sql
run_sql_file Database/Leave/005_LeaveModuleSchema.sql
run_sql_file Database/048_CompanyWorkingCalendar.sql
run_sql_file Database/Payroll/006_PayrollModuleSchema.sql
run_sql_file Database/Payroll/091_PayrollDisputesClaimsShifts.sql
run_sql_file Database/Leave/092_CompanyCalendarShifts.sql
run_sql_file Database/Leave/103_DepartmentShiftsAndLeaveProration.sql
run_sql_file Database/141_LearningModuleFoundation.sql
run_sql_file Database/144_CourseTargetAudience.sql
run_sql_file Database/151_CourseEnrollmentRemovalMarker.sql
run_sql_file Database/153_SharedCourseLibrary.sql
run_sql_file Database/155_CourseQuizVersionAndBackfillFix.sql
run_sql_file Database/157_EmployeeSkillsAndCourseSkills.sql
run_sql_file Database/PersonalDemoFiscalYear.sql
run_sql_file Database/Leave/181_LeaveCarryForwardElections.sql
run_approved_sql ApproveKpiAppraisal Database/143_KpiAppraisalWorkflow.sql
run_approved_sql ApproveKpiAppraisal Database/230_AppraisalWrittenGoals.sql
run_approved_sql ApproveAppraisalFinalizer Database/147_AppraisalAssignedHr.sql
run_approved_sql ApproveCorporateKpiStrategy Database/175_CorporateKpiStrategy.sql
run_sql_file Database/212_AppraisalResultRelease.sql
run_sql_file Database/213_AppraisalCycleManagers.sql
run_sql_file Database/231_AppraisalReviewerQueue.sql
complete_personal_schema
"${sqlcmd[@]}" -d "$database_name" -Q "
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='PERSONAL_DOCKER_V1')
    INSERT dbo.hrms_setup_versions(version_key) VALUES ('PERSONAL_DOCKER_V1');"
printf "Personal Docker setup complete. Start the app with dotnet run.\n"
