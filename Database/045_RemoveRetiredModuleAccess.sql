/*
    HQ HRMS - permanently remove retired menu entries from the configurable
    module/access catalogue.

    Earlier consolidation scripts first copied the strongest legacy permissions
    to each surviving page. This final cleanup then:
      - preserves Employee Profile access on Employee List;
      - deletes permission rows for obsolete modules;
      - soft-deletes the obsolete module rows so they cannot return to Module
        Setup, Access Right Setup, or the role-based sidebar.

    My Profile SELF-service authorization rows are intentionally retained. They
    are internal section boundaries for one product page, not separate menu pages.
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
    THROW 55560, 'Module metadata is incomplete. Run the earlier database setup scripts first.', 1;
GO

BEGIN TRANSACTION;

DECLARE @retired TABLE (module_code varchar(100) NOT NULL PRIMARY KEY);
INSERT INTO @retired (module_code) VALUES
    ('EMP_PROFILE'),
    ('EMPLOYMENT_INFORMATION'),
    ('PERSONAL_INFORMATION'),
    ('CONTACT_INFORMATION'),
    ('EMERGENCY_CONTACTS'),
    ('BANK_INFORMATION'),
    ('STATUTORY_INFORMATION'),
    ('DEPENDANTS'),
    ('DOCUMENTS'),
    ('PROMOTION'),
    ('DEPT_POSITION_CHANGE'),
    ('ASSIGNMENT_HISTORY'),
    ('EXIT_DETAILS'),
    ('CLEARANCE'),
    ('EMP_DIRECTORY'),
    ('EMPLOYEE_NEW_HIRE'),
    ('EMPLOYMENT_MANAGEMENT'),
    ('EMPLOYEE_EXIT');

DECLARE @employee_list_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMPLOYEE_LIST' AND deleted_at IS NULL
);

IF @employee_list_id IS NULL
    THROW 55561, 'EMPLOYEE_LIST is missing; Employee Profile permissions cannot be preserved safely.', 1;

/* Preserve the strongest profile/Employee List grant for each group and company. */
IF OBJECT_ID(N'tempdb..#employee_list_permissions') IS NOT NULL
    DROP TABLE #employee_list_permissions;

SELECT permission.role_id,
       permission.company_id,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_view))) AS can_view,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_create))) AS can_create,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_edit))) AS can_edit,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_delete))) AS can_delete,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_approve))) AS can_approve,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_export))) AS can_export,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_view_sensitive))) AS can_view_sensitive
INTO #employee_list_permissions
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
WHERE module_row.module_code IN
      ('EMPLOYEE_LIST', 'EMP_PROFILE', 'EMPLOYMENT_INFORMATION', 'PERSONAL_INFORMATION',
       'CONTACT_INFORMATION', 'EMERGENCY_CONTACTS', 'BANK_INFORMATION',
       'STATUTORY_INFORMATION', 'DEPENDANTS', 'DOCUMENTS')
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
JOIN #employee_list_permissions merged
  ON merged.role_id = target_permission.role_id
 AND (merged.company_id = target_permission.company_id
      OR (merged.company_id IS NULL AND target_permission.company_id IS NULL))
WHERE target_permission.module_id = @employee_list_id;

INSERT dbo.role_module_permissions
    (id, company_id, role_id, module_id, can_view, can_create, can_edit,
     can_delete, can_approve, can_export, can_view_sensitive)
SELECT NEXT VALUE FOR dbo.seq_role_module_permissions,
       merged.company_id, merged.role_id, @employee_list_id,
       merged.can_view, merged.can_create, merged.can_edit, merged.can_delete,
       merged.can_approve, merged.can_export, merged.can_view_sensitive
FROM #employee_list_permissions merged
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions target_permission
    WHERE target_permission.module_id = @employee_list_id
      AND target_permission.role_id = merged.role_id
      AND (target_permission.company_id = merged.company_id
           OR (target_permission.company_id IS NULL AND merged.company_id IS NULL))
);

DECLARE @removed_permissions int = 0;
DELETE permission
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
JOIN @retired retired ON retired.module_code = module_row.module_code;
SET @removed_permissions = @@ROWCOUNT;

DECLARE @retired_modules int = 0;
UPDATE module_row
SET is_active = 0,
    deleted_at = COALESCE(module_row.deleted_at, sysdatetimeoffset()),
    updated_at = sysdatetimeoffset()
FROM dbo.modules module_row
JOIN @retired retired ON retired.module_code = module_row.module_code
WHERE module_row.deleted_at IS NULL OR module_row.is_active = 1;
SET @retired_modules = @@ROWCOUNT;

COMMIT TRANSACTION;

SELECT @retired_modules AS retired_modules,
       @removed_permissions AS removed_permission_rows;
PRINT 'Retired modules and obsolete access-right rows removed from the configurable catalogue.';
GO
