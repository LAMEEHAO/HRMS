/* HQ HRMS - read-only verification for 031_AddEmployeeModule.sql. */
SET NOCOUNT ON;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules page_row
    JOIN dbo.modules parent ON parent.id = page_row.parent_module_id
    WHERE page_row.module_code = 'ADD_EMPLOYEE' AND page_row.deleted_at IS NULL
      AND page_row.module_type = 'PAGE' AND page_row.route_slug = 'add-employee'
      AND parent.module_code = 'EMPLOYEE_NEW_HIRE'
)
    THROW 55110, 'ADD_EMPLOYEE is missing, is not a PAGE with slug add-employee, or is not under EMPLOYEE_NEW_HIRE.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules group_row
    JOIN dbo.modules parent ON parent.id = group_row.parent_module_id
    WHERE group_row.module_code = 'EMPLOYEE_NEW_HIRE' AND group_row.deleted_at IS NULL
      AND group_row.module_type = 'GROUP' AND group_row.route_slug IS NULL
      AND parent.module_code = 'EMPLOYEE'
)
    THROW 55111, 'EMPLOYEE_NEW_HIRE is missing, is not a GROUP without slug, or is not under EMPLOYEE.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'ADD_EMPLOYEE' AND deleted_at IS NULL
      AND NOT (supports_create = 1 AND supports_edit = 0 AND supports_delete = 0
               AND supports_approve = 0 AND supports_export = 0 AND is_sensitive = 1)
)
    THROW 55112, 'ADD_EMPLOYEE capability flags must be create + sensitive only.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('ADD_EMPLOYEE', 'EMPLOYEE_NEW_HIRE') AND deleted_at IS NULL
      AND (workspace_scope <> 'COMPANY' OR data_scope <> 'COMPANY')
)
    THROW 55113, 'Add Employee modules must be COMPANY owned with COMPANY data scope.', 1;

IF EXISTS
(
    SELECT route_slug FROM dbo.modules
    WHERE route_slug = 'add-employee' AND deleted_at IS NULL
    GROUP BY route_slug HAVING COUNT(*) > 1
)
    THROW 55114, 'Duplicate active add-employee route slug.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE module_row.module_code = 'ADD_EMPLOYEE'
      AND (permission.can_edit = 1 OR permission.can_delete = 1 OR permission.can_approve = 1 OR permission.can_export = 1
           OR (permission.can_view = 0 AND (permission.can_create = 1 OR permission.can_view_sensitive = 1)))
)
    THROW 55115, 'An ADD_EMPLOYEE permission grants an unsupported right or a right without view.', 1;

/* Reports only: administrators may legitimately revoke or change these rights. */
SELECT id, module_code, module_name, parent_module_id, module_type, route_slug, sort_order,
       supports_create, is_sensitive, workspace_scope, data_scope, is_active
FROM dbo.modules
WHERE module_code IN ('EMPLOYEE_NEW_HIRE', 'ADD_EMPLOYEE')
ORDER BY module_type, module_code;

SELECT COALESCE(company_row.company_code, '(global template)') AS company, role_row.role_code,
       permission.can_view, permission.can_create, permission.can_view_sensitive
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
JOIN dbo.roles role_row ON role_row.id = permission.role_id
LEFT JOIN dbo.companies company_row ON company_row.id = permission.company_id
WHERE module_row.module_code = 'ADD_EMPLOYEE'
ORDER BY company, role_row.role_code;

/* (scope, role) pairs that can view the page but miss a view row on an
   ancestor group, so the sidebar link cannot render for them. */
SELECT COALESCE(company_row.company_code, '(global template)') AS company, role_row.role_code,
       ancestor.module_code AS missing_group_view
FROM dbo.role_module_permissions permission
JOIN dbo.modules page_row ON page_row.id = permission.module_id AND page_row.module_code = 'ADD_EMPLOYEE'
JOIN dbo.modules ancestor ON ancestor.module_code IN ('EMPLOYEE_NEW_HIRE', 'EMPLOYEE') AND ancestor.deleted_at IS NULL
JOIN dbo.roles role_row ON role_row.id = permission.role_id
LEFT JOIN dbo.companies company_row ON company_row.id = permission.company_id
WHERE permission.can_view = 1
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions group_grant
      WHERE group_grant.role_id = permission.role_id
        AND group_grant.module_id = ancestor.id
        AND group_grant.can_view = 1
        AND ((permission.company_id IS NULL AND group_grant.company_id IS NULL) OR group_grant.company_id = permission.company_id)
  )
ORDER BY company, role_row.role_code, missing_group_view;

PRINT 'Add Employee module verified.';
GO
