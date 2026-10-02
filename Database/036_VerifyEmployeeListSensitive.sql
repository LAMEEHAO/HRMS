/* HQ HRMS - read-only verification for 035_EmployeeListSensitive.sql. */
SET NOCOUNT ON;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'EMPLOYEE_LIST' AND route_slug = 'employee-list' AND deleted_at IS NULL
)
    THROW 55401, 'Employee List (EMPLOYEE_LIST) is missing or soft-deleted.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'EMPLOYEE_LIST' AND deleted_at IS NULL AND is_sensitive = 0
)
    THROW 55402, 'Employee List is not marked sensitive; its sensitive cards stay hidden for everyone.', 1;

/* 035 records the key only when the one-time grant could apply (module sensitive, which
   55401/55402 already guarantee here, and the HR_MANAGER group present). Without the
   HR_MANAGER group a missing key is expected: a later 035 run performs the grant. */
IF (OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
    OR NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'EMPLOYEE_LIST_SENSITIVE_V1'))
   AND EXISTS (SELECT 1 FROM dbo.roles WHERE role_code = 'HR_MANAGER' AND deleted_at IS NULL)
    THROW 55403, 'The EMPLOYEE_LIST_SENSITIVE_V1 setup version is missing. Run 035_EmployeeListSensitive.sql.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.roles WHERE role_code = 'HR_MANAGER' AND deleted_at IS NULL)
    PRINT 'No HR_MANAGER group exists; the one-time HR Manager View sensitive grant is still pending (expected).';

/* Same invariant as 007/010: a saved right never exceeds what the module supports. */
IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE module_row.module_code = 'EMPLOYEE_LIST'
      AND (permission.can_view_sensitive = 1 AND module_row.is_sensitive = 0)
)
    THROW 55404, 'An Employee List permission grants View sensitive on a non-sensitive module.', 1;

/* View sensitive without View is meaningless and is never written by 035. */
IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE module_row.module_code = 'EMPLOYEE_LIST'
      AND permission.can_view = 0
      AND permission.can_view_sensitive = 1
)
    THROW 55405, 'An Employee List permission grants View sensitive without View.', 1;

/* Reports only. An administrator may have removed HR Manager View sensitive after 035;
   that is a valid decision, so it is reported rather than treated as a failure. */
SELECT role_row.role_code,
       CASE WHEN permission.company_id IS NULL THEN 'GLOBAL TEMPLATE' ELSE CONVERT(varchar(20), permission.company_id) END AS company,
       permission.can_view, permission.can_view_sensitive
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
JOIN dbo.roles role_row ON role_row.id = permission.role_id
WHERE module_row.module_code = 'EMPLOYEE_LIST'
ORDER BY role_row.role_code, permission.company_id;

PRINT 'Employee List sensitive setup verified.';
GO
