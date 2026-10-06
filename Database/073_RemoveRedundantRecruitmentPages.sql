/*
    HQ HRMS - retire recruitment pages superseded by Recruitment Management.

    These legacy pages duplicated the consolidated recruitment workflow and were
    still rendered by the database-driven sidebar, Module Setup and Access Right
    Setup. Keep their module rows for audit/history, but archive them and revoke
    every saved capability so they cannot remain accessible through an old grant.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55300, 'Run this migration against HRMS.', 1;

BEGIN TRANSACTION;

DECLARE @retired TABLE (module_code varchar(100) PRIMARY KEY);
INSERT @retired(module_code)
VALUES
    ('INTERNAL_JOB_VACANCIES'),
    ('DEPARTMENT_VACANCIES'),
    ('ASSIGNED_CANDIDATES'),
    ('ASSIGNED_INTERVIEWS'),
    ('HIRING_REQUESTS'),
    ('MY_INTERVIEWS');

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

UPDATE module_row
SET is_active = 0,
    deleted_at = COALESCE(module_row.deleted_at, @now),
    updated_at = @now
FROM dbo.modules module_row
JOIN @retired retired ON retired.module_code = module_row.module_code
WHERE module_row.deleted_at IS NULL
   OR module_row.is_active <> 0;

-- Permission rows have no deleted_at column. Retain them for historical
-- traceability, but revoke every capability just like Module Setup deletion.
UPDATE permission
SET can_view = 0,
    can_create = 0,
    can_edit = 0,
    can_delete = 0,
    can_approve = 0,
    can_export = 0,
    can_view_sensitive = 0
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
JOIN @retired retired ON retired.module_code = module_row.module_code
WHERE permission.can_view <> 0
   OR permission.can_create <> 0
   OR permission.can_edit <> 0
   OR permission.can_delete <> 0
   OR permission.can_approve <> 0
   OR permission.can_export <> 0
   OR permission.can_view_sensitive <> 0;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'REMOVE_REDUNDANT_RECRUITMENT_PAGES_V1'
)
BEGIN
    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('REMOVE_REDUNDANT_RECRUITMENT_PAGES_V1');
END;

COMMIT TRANSACTION;

PRINT 'Redundant Recruitment pages archived and their access rights revoked.';
