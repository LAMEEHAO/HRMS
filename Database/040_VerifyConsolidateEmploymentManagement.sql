/* Read-only verification for 039_ConsolidateEmploymentManagement.sql. */
SET NOCOUNT ON;

DECLARE @target_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'ASSIGNMENT_TRANSFER' AND deleted_at IS NULL
);

IF @target_id IS NULL
    THROW 55510, 'The surviving Employment Management module is missing.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE id = @target_id
      AND module_name = N'Assignment & History'
      AND route_slug = 'employment-management'
      AND module_type = 'PAGE'
      AND is_active = 1
)
    THROW 55511, 'The surviving Employment Management module is not configured correctly.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('PROMOTION', 'DEPT_POSITION_CHANGE', 'ASSIGNMENT_HISTORY')
      AND deleted_at IS NULL
      AND is_active = 1
)
    THROW 55512, 'One or more duplicate Employment Management pages are still active.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions source_permission
    JOIN dbo.modules source_module ON source_module.id = source_permission.module_id
    WHERE source_module.module_code IN
          ('PROMOTION', 'DEPT_POSITION_CHANGE', 'ASSIGNMENT_HISTORY')
      AND source_permission.can_view = 1
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions target_permission
          WHERE target_permission.module_id = @target_id
            AND target_permission.role_id = source_permission.role_id
            AND target_permission.can_view = 1
            AND (target_permission.company_id = source_permission.company_id
                 OR (target_permission.company_id IS NULL AND source_permission.company_id IS NULL))
      )
)
    THROW 55513, 'A legacy view grant was not preserved on the consolidated page.', 1;

SELECT module_row.id, module_row.module_code, module_row.module_name,
       module_row.route_slug, module_row.is_active,
       (SELECT COUNT(*) FROM dbo.role_module_permissions permission
        WHERE permission.module_id = module_row.id AND permission.can_view = 1) AS view_grants
FROM dbo.modules module_row
WHERE module_row.module_code IN
      ('ASSIGNMENT_TRANSFER', 'PROMOTION', 'DEPT_POSITION_CHANGE', 'ASSIGNMENT_HISTORY')
ORDER BY module_row.sort_order, module_row.module_code;

PRINT 'Employment Management consolidation verified.';
GO
