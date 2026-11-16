/*
    HQ HRMS - Verify Offer Letter Templates Child Module and Permissions (185)
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55490, 'Run this verification against HRMS or a disposable HRMS test database.', 1;

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'OFFER_LETTER_TEMPLATES_MODULE_V1')
        THROW 55491, 'Version key OFFER_LETTER_TEMPLATES_MODULE_V1 is missing.', 1;
END;

DECLARE @setup_id bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code IN ('RECRUITMENT_SETUP', 'RECRUITMENT')
      AND deleted_at IS NULL
    ORDER BY CASE WHEN module_code = 'RECRUITMENT_SETUP' THEN 0 ELSE 1 END, id
);

IF @setup_id IS NULL
    THROW 55492, 'RECRUITMENT_SETUP module is missing.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'OFFER_LETTER_TEMPLATES'
      AND parent_module_id = @setup_id
      AND route_slug = 'offer-letter-templates'
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55493, 'OFFER_LETTER_TEMPLATES child module is missing, inactive, or misconfigured.', 1;

DECLARE @offer_templates_id bigint = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'OFFER_LETTER_TEMPLATES' AND deleted_at IS NULL);

IF NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions p
    JOIN dbo.roles r ON r.id = p.role_id
    WHERE p.module_id = @offer_templates_id
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN', 'SYSTEM_DEVELOPER')
      AND p.can_view = 1
)
    THROW 55494, 'Default role module permissions for OFFER_LETTER_TEMPLATES are missing.', 1;

PRINT 'Migration 185 (Offer Letter Templates Child Module and Permissions) verified successfully.';
