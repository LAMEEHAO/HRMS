/*
    HQ HRMS - Relocate Onboarding User Groups Setup & Email Delivery Status to System Setup (190)

    Preserves module IDs, route slugs, workspace/data scopes, and existing role_module_permissions / module_actions.
    1. Moves RECRUITMENT_USER_GROUPS_SETUP under SYSTEM_COMPANY_ADMIN (Current Company Administration, sort_order = 40).
    2. Moves RECRUITMENT_EMAIL_DELIVERY under SYSTEM_CONFIGURATION (System Configuration, sort_order = 50).
    3. Records 'SYSTEM_SETUP_ONBOARDING_GROUPS_AND_EMAIL_DELIVERY_V1' in dbo.hrms_setup_versions.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55520, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @company_admin_id bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code IN ('SYSTEM_COMPANY_ADMIN', 'IT_SETUP', 'SYSTEM')
      AND deleted_at IS NULL
    ORDER BY CASE module_code
        WHEN 'SYSTEM_COMPANY_ADMIN' THEN 0
        WHEN 'IT_SETUP' THEN 1
        ELSE 2
    END, id
);

IF @company_admin_id IS NULL
    THROW 55521, 'SYSTEM_COMPANY_ADMIN container module could not be resolved.', 1;

DECLARE @sys_config_id bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code IN ('SYSTEM_CONFIGURATION', 'IT_SETUP', 'SYSTEM')
      AND deleted_at IS NULL
    ORDER BY CASE module_code
        WHEN 'SYSTEM_CONFIGURATION' THEN 0
        WHEN 'IT_SETUP' THEN 1
        ELSE 2
    END, id
);

IF @sys_config_id IS NULL
    THROW 55522, 'SYSTEM_CONFIGURATION container module could not be resolved.', 1;

UPDATE dbo.modules
SET parent_module_id = @company_admin_id,
    module_name = N'Assignable User Groups',
    description = N'Configure which active HRMS user groups are assignable vs. restricted in the selected company.',
    sort_order = 40,
    is_active = 1,
    deleted_at = NULL,
    updated_at = @now
WHERE module_code = 'RECRUITMENT_USER_GROUPS_SETUP';

UPDATE dbo.modules
SET parent_module_id = @sys_config_id,
    module_name = N'Email Delivery Status',
    description = N'Monitor outgoing system, onboarding, and recruitment emails and SMTP delivery attempts.',
    sort_order = 50,
    is_active = 1,
    deleted_at = NULL,
    updated_at = @now
WHERE module_code = 'RECRUITMENT_EMAIL_DELIVERY';

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'SYSTEM_SETUP_ONBOARDING_GROUPS_AND_EMAIL_DELIVERY_V1')
    BEGIN
        INSERT dbo.hrms_setup_versions (version_key)
        VALUES ('SYSTEM_SETUP_ONBOARDING_GROUPS_AND_EMAIL_DELIVERY_V1');
    END;
END;

COMMIT TRANSACTION;
