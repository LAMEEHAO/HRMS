/*
    HQ HRMS - Retire Combined Recruitment Modules

    Retires recruitment-management and recruitment-tools from the sidebar,
    Module Setup, and Access Right Setup by archiving them and revoking
    saved capabilities, while preserving module records for audit and URL redirects.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS'
    THROW 55440, 'Run this migration against HRMS.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @retired TABLE (route_slug varchar(150) PRIMARY KEY);
INSERT @retired(route_slug)
VALUES
    ('recruitment-management'),
    ('recruitment-tools');

-- 1. Archive the combined modules so they do not show in menus
UPDATE m
SET is_active = 0,
    deleted_at = COALESCE(m.deleted_at, @now),
    updated_at = @now
FROM dbo.modules m
JOIN @retired r ON r.route_slug = m.route_slug
WHERE m.deleted_at IS NULL
   OR m.is_active <> 0;

-- 2. Revoke capabilities in role_module_permissions
UPDATE p
SET can_view = 0,
    can_create = 0,
    can_edit = 0,
    can_delete = 0,
    can_approve = 0,
    can_export = 0,
    can_view_sensitive = 0
FROM dbo.role_module_permissions p
JOIN dbo.modules m ON m.id = p.module_id
JOIN @retired r ON r.route_slug = m.route_slug
WHERE p.can_view <> 0
   OR p.can_create <> 0
   OR p.can_edit <> 0
   OR p.can_delete <> 0
   OR p.can_approve <> 0
   OR p.can_export <> 0
   OR p.can_view_sensitive <> 0;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RETIRE_COMBINED_RECRUITMENT_MODULES_V1'
)
BEGIN
    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('RETIRE_COMBINED_RECRUITMENT_MODULES_V1');
END;

COMMIT TRANSACTION;

PRINT 'Combined recruitment modules archived and permissions revoked.';
