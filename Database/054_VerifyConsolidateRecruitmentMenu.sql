/* Read-only verification for the consolidated Recruitment module. */
SET NOCOUNT ON;
IF DB_NAME() <> 'HRMS' THROW 55230, 'Expected HRMS database.', 1;

DECLARE @target_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'JOB_VACANCIES'
      AND module_name = N'Recruitment Management'
      AND route_slug = 'recruitment-management'
      AND module_type = 'PAGE'
      AND is_active = 1
      AND deleted_at IS NULL
);

IF @target_id IS NULL
    THROW 55231, 'The active Recruitment Management page is missing.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('CANDIDATES_APPLICANTS', 'INTERVIEWS', 'JOB_OFFERS', 'RECRUITMENT_RECORDS')
      AND (deleted_at IS NULL OR is_active = 1)
)
    THROW 55232, 'One or more duplicate Recruitment pages are still active.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE module_row.module_code IN
          ('CANDIDATES_APPLICANTS', 'INTERVIEWS', 'JOB_OFFERS', 'RECRUITMENT_RECORDS')
)
    THROW 55233, 'Obsolete Recruitment access-right rows remain.', 1;

IF EXISTS
(
    SELECT route_slug
    FROM dbo.modules
    WHERE deleted_at IS NULL AND route_slug IS NOT NULL
    GROUP BY route_slug
    HAVING COUNT(*) > 1
)
    THROW 55234, 'An active route slug is duplicated.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE id = @target_id
      AND (supports_create = 0 OR supports_edit = 0 OR supports_delete = 0
           OR supports_approve = 0 OR supports_export = 0 OR is_sensitive = 0)
)
    THROW 55235, 'The consolidated Recruitment page does not expose all required capability controls.', 1;

SELECT module_code, module_name, route_slug, supports_create, supports_edit,
       supports_delete, supports_approve, supports_export, is_sensitive
FROM dbo.modules
WHERE id = @target_id;

SELECT COUNT(*) AS consolidated_permission_rows
FROM dbo.role_module_permissions
WHERE module_id = @target_id;

PRINT 'Recruitment sidebar, Module Setup, and Access Right Setup are aligned to one page.';
GO
