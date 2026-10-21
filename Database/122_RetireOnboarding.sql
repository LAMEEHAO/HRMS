/*
    HQ HRMS - Retire Onboarding Stage
    
    Retires RECRUITMENT_ONBOARDING and ONBOARDING_STAGES_SETUP from the
    sidebar, Module Setup, and Access Right Setup by archiving them and revoking
    saved capabilities/permissions, and removes the 'onboarding.complete_task'
    module action.
    
    Historical data in onboarding tables (onboarding_cases, onboarding_tasks,
    onboarding_stage_definitions, onboarding_task_templates) is preserved for audit.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55990, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @retired TABLE (module_code varchar(100) NOT NULL PRIMARY KEY, route_slug varchar(150) NOT NULL);
INSERT INTO @retired (module_code, route_slug)
VALUES
    ('RECRUITMENT_ONBOARDING', 'recruitment-onboarding'),
    ('ONBOARDING_STAGES_SETUP', 'onboarding-stages-setup');

-- 1. Soft-delete / deactivate the modules
UPDATE m
SET is_active = 0,
    deleted_at = COALESCE(m.deleted_at, @now),
    updated_at = @now
FROM dbo.modules m
JOIN @retired r ON r.module_code = m.module_code OR r.route_slug = m.route_slug
WHERE m.deleted_at IS NULL
   OR m.is_active <> 0;

-- 2. Remove role_module_action_permissions for retired module actions
DELETE p
FROM dbo.role_module_action_permissions p
JOIN dbo.module_actions ma ON ma.id = p.module_action_id
LEFT JOIN dbo.modules m ON m.id = ma.module_id
LEFT JOIN @retired r ON (r.module_code = m.module_code OR r.route_slug = m.route_slug)
WHERE ma.action_code = 'onboarding.complete_task'
   OR r.module_code IS NOT NULL;

-- 3. Remove / soft-delete module actions for onboarding
DELETE ma
FROM dbo.module_actions ma
LEFT JOIN dbo.modules m ON m.id = ma.module_id
LEFT JOIN @retired r ON (r.module_code = m.module_code OR r.route_slug = m.route_slug)
WHERE ma.action_code = 'onboarding.complete_task'
   OR r.module_code IS NOT NULL;

-- 4. Delete role_module_permissions rows for the retired modules
DELETE p
FROM dbo.role_module_permissions p
JOIN dbo.modules m ON m.id = p.module_id
JOIN @retired r ON (r.module_code = m.module_code OR r.route_slug = m.route_slug);

-- 5. Record migration version
IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RETIRE_ONBOARDING_V1'
)
BEGIN
    INSERT dbo.hrms_setup_versions (version_key)
    VALUES ('RETIRE_ONBOARDING_V1');
END;

COMMIT TRANSACTION;

PRINT 'Onboarding modules retired, permissions revoked, and onboarding.complete_task action removed.';
