/* Read-only verification for the consolidated Recruitment navigation. */
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55310, 'Expected HRMS database.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'recruitment-management'
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55311, 'Recruitment Management must remain active.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'recruitment-tools'
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55312, 'Recruitment Tools must remain active.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN
    (
        'INTERNAL_JOB_VACANCIES', 'DEPARTMENT_VACANCIES',
        'ASSIGNED_CANDIDATES', 'ASSIGNED_INTERVIEWS',
        'HIRING_REQUESTS', 'MY_INTERVIEWS'
    )
      AND (is_active <> 0 OR deleted_at IS NULL)
)
    THROW 55313, 'A redundant Recruitment page is still active.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE module_row.module_code IN
    (
        'INTERNAL_JOB_VACANCIES', 'DEPARTMENT_VACANCIES',
        'ASSIGNED_CANDIDATES', 'ASSIGNED_INTERVIEWS',
        'HIRING_REQUESTS', 'MY_INTERVIEWS'
    )
      AND
      (
          permission.can_view <> 0 OR permission.can_create <> 0
          OR permission.can_edit <> 0 OR permission.can_delete <> 0
          OR permission.can_approve <> 0 OR permission.can_export <> 0
          OR permission.can_view_sensitive <> 0
      )
)
    THROW 55314, 'A redundant Recruitment page still has an access-right grant.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'REMOVE_REDUNDANT_RECRUITMENT_PAGES_V1'
)
    THROW 55315, 'The redundant Recruitment page retirement is not recorded.', 1;

SELECT module_code, module_name, route_slug, is_active, deleted_at
FROM dbo.modules
WHERE module_code IN
(
    'INTERNAL_JOB_VACANCIES', 'DEPARTMENT_VACANCIES',
    'ASSIGNED_CANDIDATES', 'ASSIGNED_INTERVIEWS',
    'HIRING_REQUESTS', 'MY_INTERVIEWS'
)
ORDER BY module_name;

PRINT 'Recruitment sidebar, Module Setup and Access Right Setup contain only the consolidated pages.';
