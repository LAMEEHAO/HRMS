/*
    HQ HRMS - Migration 107: Retire Onboarding Task Templates & Checklists
    Candidate data, statutory, bank details, and company email credentials
    are collected during pre-hire submission and directly transferred to HRMS
    during employee conversion. Task checklist templates are retired.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.onboarding_tasks', 'U') IS NOT NULL
BEGIN
    UPDATE dbo.onboarding_tasks
    SET deleted_at = SYSUTCDATETIME()
    WHERE deleted_at IS NULL;
END

IF OBJECT_ID('dbo.onboarding_task_templates', 'U') IS NOT NULL
BEGIN
    UPDATE dbo.onboarding_task_templates
    SET is_active = 0, deleted_at = SYSUTCDATETIME()
    WHERE deleted_at IS NULL;
END

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
AND NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RETIRE_ONBOARDING_TASKS_V1')
    INSERT INTO dbo.hrms_setup_versions(version_key, applied_at) VALUES ('RETIRE_ONBOARDING_TASKS_V1', SYSUTCDATETIME());

COMMIT TRANSACTION;
PRINT 'Migration 107: Onboarding task templates retired successfully.';
