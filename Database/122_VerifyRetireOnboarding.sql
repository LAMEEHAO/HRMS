/*
    HQ HRMS - Verify Retire Onboarding Stage
*/
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55990, 'Expected HRMS or a disposable HRMS test database.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RETIRE_ONBOARDING_V1'
)
    THROW 55991, 'Version key RETIRE_ONBOARDING_V1 is missing from dbo.hrms_setup_versions.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('RECRUITMENT_ONBOARDING', 'ONBOARDING_STAGES_SETUP')
      AND (is_active = 1 OR deleted_at IS NULL)
)
    THROW 55992, 'Modules RECRUITMENT_ONBOARDING or ONBOARDING_STAGES_SETUP are still active or not soft-deleted.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions p
    JOIN dbo.modules m ON m.id = p.module_id
    WHERE m.module_code IN ('RECRUITMENT_ONBOARDING', 'ONBOARDING_STAGES_SETUP')
)
    THROW 55993, 'Role module permissions still exist for retired onboarding modules.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.module_actions
    WHERE action_code = 'onboarding.complete_task'
)
    THROW 55994, 'Module action onboarding.complete_task still exists in dbo.module_actions.', 1;

PRINT 'Migration 122 verified: Onboarding modules retired and permissions cleanly removed.';
