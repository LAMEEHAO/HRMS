/*
    HQ HRMS - Verify Relocation of Onboarding User Groups Setup & Email Delivery Status (191)
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55530, 'Run this verification against HRMS or a disposable HRMS test database.', 1;

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'SYSTEM_SETUP_ONBOARDING_GROUPS_AND_EMAIL_DELIVERY_V1')
        THROW 55531, 'Version key SYSTEM_SETUP_ONBOARDING_GROUPS_AND_EMAIL_DELIVERY_V1 is missing.', 1;
END;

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

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_USER_GROUPS_SETUP'
      AND parent_module_id = @company_admin_id
      AND route_slug = 'recruitment-user-groups-setup'
      AND sort_order = 40
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55532, 'RECRUITMENT_USER_GROUPS_SETUP is not relocated under SYSTEM_COMPANY_ADMIN cleanly.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_EMAIL_DELIVERY'
      AND parent_module_id = @sys_config_id
      AND route_slug = 'recruitment-email-delivery'
      AND sort_order = 50
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55533, 'RECRUITMENT_EMAIL_DELIVERY is not relocated under SYSTEM_CONFIGURATION cleanly.', 1;

PRINT 'Migration 190 (Relocate Onboarding User Groups Setup & Email Delivery Status) verified successfully.';
