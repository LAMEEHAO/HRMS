/*
    HQ HRMS - Verify Onboarding User Groups Setup & Restricted Roles Migration (187)
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55510, 'Run this verification against HRMS or a disposable HRMS test database.', 1;

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_RESTRICTED_ROLES_MODULE_V1')
        THROW 55511, 'Version key RECRUITMENT_RESTRICTED_ROLES_MODULE_V1 is missing.', 1;
END;

IF OBJECT_ID('dbo.seq_recruitment_restricted_roles', 'SO') IS NULL
    THROW 55512, 'Sequence dbo.seq_recruitment_restricted_roles is missing.', 1;

IF OBJECT_ID('dbo.recruitment_restricted_roles', 'U') IS NULL
    THROW 55513, 'Table dbo.recruitment_restricted_roles is missing.', 1;

DECLARE @setup_id bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code IN ('RECRUITMENT_SETUP', 'RECRUITMENT')
      AND deleted_at IS NULL
    ORDER BY CASE WHEN module_code = 'RECRUITMENT_SETUP' THEN 0 ELSE 1 END, id
);

IF @setup_id IS NULL
    THROW 55514, 'RECRUITMENT_SETUP module is missing.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_USER_GROUPS_SETUP'
      AND parent_module_id = @setup_id
      AND route_slug = 'recruitment-user-groups-setup'
      AND supports_edit = 1
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55515, 'RECRUITMENT_USER_GROUPS_SETUP child module is missing, inactive, or misconfigured.', 1;

PRINT 'Migration 187 (Onboarding User Groups Setup & Restricted Roles) verified successfully.';
