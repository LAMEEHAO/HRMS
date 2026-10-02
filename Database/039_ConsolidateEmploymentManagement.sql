/*
    HQ HRMS - consolidate four duplicate Employment Management menu pages.

    ASSIGNMENT_TRANSFER is reused as the surviving page so no module or permission
    records need to be duplicated. Its label and route become Assignment & History /
    employment-management. PROMOTION, DEPT_POSITION_CHANGE and ASSIGNMENT_HISTORY
    remain stored for audit/history but are inactive.

    Permissions from all four legacy pages are unioned into the surviving page for
    every role and company scope. This preserves the strongest access a group already
    held while allowing the old sidebar entries to disappear safely.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
   OR OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 55500, 'Module metadata is incomplete. Run the earlier database setup scripts first.', 1;
GO

BEGIN TRANSACTION;

DECLARE @target_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'ASSIGNMENT_TRANSFER' AND deleted_at IS NULL
);

IF @target_id IS NULL
    THROW 55501, 'ASSIGNMENT_TRANSFER was not found; the consolidated page cannot be created safely.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'employment-management'
      AND id <> @target_id
      AND deleted_at IS NULL
)
    THROW 55502, 'The employment-management route is already owned by another module.', 1;

IF OBJECT_ID(N'tempdb..#merged_permissions') IS NOT NULL DROP TABLE #merged_permissions;
SELECT permission.role_id,
       permission.company_id,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_view))) AS can_view,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_create))) AS can_create,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_edit))) AS can_edit,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_delete))) AS can_delete,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_approve))) AS can_approve,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_export))) AS can_export,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_view_sensitive))) AS can_view_sensitive
INTO #merged_permissions
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
WHERE module_row.module_code IN
      ('ASSIGNMENT_TRANSFER', 'PROMOTION', 'DEPT_POSITION_CHANGE', 'ASSIGNMENT_HISTORY')
GROUP BY permission.role_id, permission.company_id;

UPDATE target_permission
SET can_view = merged.can_view,
    can_create = merged.can_create,
    can_edit = merged.can_edit,
    can_delete = merged.can_delete,
    can_approve = merged.can_approve,
    can_export = merged.can_export,
    can_view_sensitive = merged.can_view_sensitive
FROM dbo.role_module_permissions target_permission
JOIN #merged_permissions merged
  ON merged.role_id = target_permission.role_id
 AND (merged.company_id = target_permission.company_id
      OR (merged.company_id IS NULL AND target_permission.company_id IS NULL))
WHERE target_permission.module_id = @target_id;

INSERT dbo.role_module_permissions
    (id, company_id, role_id, module_id, can_view, can_create, can_edit,
     can_delete, can_approve, can_export, can_view_sensitive)
SELECT NEXT VALUE FOR dbo.seq_role_module_permissions,
       merged.company_id, merged.role_id, @target_id, merged.can_view,
       merged.can_create, merged.can_edit, merged.can_delete,
       merged.can_approve, merged.can_export, merged.can_view_sensitive
FROM #merged_permissions merged
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions target_permission
    WHERE target_permission.module_id = @target_id
      AND target_permission.role_id = merged.role_id
      AND (target_permission.company_id = merged.company_id
           OR (target_permission.company_id IS NULL AND merged.company_id IS NULL))
);

UPDATE dbo.modules
SET module_name = N'Assignment & History',
    route_slug = 'employment-management',
    description = N'Change employee assignments and review effective assignment history in one workflow.',
    sort_order = 1,
    supports_create = 1,
    supports_edit = 1,
    supports_delete = 0,
    supports_approve = 1,
    supports_export = 1,
    is_active = 1,
    updated_at = sysdatetimeoffset()
WHERE id = @target_id;

UPDATE dbo.modules
SET is_active = 0,
    updated_at = sysdatetimeoffset()
WHERE module_code IN ('PROMOTION', 'DEPT_POSITION_CHANGE', 'ASSIGNMENT_HISTORY')
  AND deleted_at IS NULL
  AND is_active = 1;

COMMIT TRANSACTION;

SELECT module_code, module_name, route_slug, is_active
FROM dbo.modules
WHERE module_code IN
      ('ASSIGNMENT_TRANSFER', 'PROMOTION', 'DEPT_POSITION_CHANGE', 'ASSIGNMENT_HISTORY')
ORDER BY sort_order, module_code;

PRINT 'Employment Management consolidated into Assignment & History.';
GO
