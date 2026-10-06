/*
    HQ HRMS - consolidate the five Recruitment menu entries into one page.

    JOB_VACANCIES is reused as the surviving module record. Existing permissions
    from every recruitment stage are unioned into it before the obsolete permission
    rows are removed. The four duplicate module rows are soft-deleted, preserving
    their metadata history while removing them from Module Setup, Access Right
    Setup, and the database-driven sidebar.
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

IF DB_NAME() <> 'HRMS'
    THROW 55220, 'Run this migration against HRMS.', 1;
IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
   OR OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 55221, 'Module metadata is incomplete. Run the earlier database setup scripts first.', 1;
GO

BEGIN TRANSACTION;

DECLARE @target_id bigint =
(
    SELECT id FROM dbo.modules WHERE module_code = 'JOB_VACANCIES'
);
DECLARE @recruitment_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT' AND module_type = 'GROUP' AND deleted_at IS NULL
);

IF @target_id IS NULL OR @recruitment_id IS NULL
    THROW 55222, 'The Recruitment module tree is incomplete.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'recruitment-management'
      AND id <> @target_id
      AND deleted_at IS NULL
)
    THROW 55223, 'The recruitment-management route is already owned by another active module.', 1;

IF OBJECT_ID(N'tempdb..#recruitment_permissions') IS NOT NULL
    DROP TABLE #recruitment_permissions;

SELECT permission.role_id,
       permission.company_id,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_view))) AS can_view,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_create))) AS can_create,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_edit))) AS can_edit,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_delete))) AS can_delete,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_approve))) AS can_approve,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_export))) AS can_export,
       CONVERT(bit, MAX(CONVERT(tinyint, permission.can_view_sensitive))) AS can_view_sensitive
INTO #recruitment_permissions
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
WHERE module_row.module_code IN
      ('JOB_VACANCIES', 'CANDIDATES_APPLICANTS', 'INTERVIEWS', 'JOB_OFFERS', 'RECRUITMENT_RECORDS')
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
JOIN #recruitment_permissions merged
  ON merged.role_id = target_permission.role_id
 AND (merged.company_id = target_permission.company_id
      OR (merged.company_id IS NULL AND target_permission.company_id IS NULL))
WHERE target_permission.module_id = @target_id;

INSERT dbo.role_module_permissions
    (id, company_id, role_id, module_id, can_view, can_create, can_edit,
     can_delete, can_approve, can_export, can_view_sensitive)
SELECT NEXT VALUE FOR dbo.seq_role_module_permissions,
       merged.company_id, merged.role_id, @target_id,
       merged.can_view, merged.can_create, merged.can_edit, merged.can_delete,
       merged.can_approve, merged.can_export, merged.can_view_sensitive
FROM #recruitment_permissions merged
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions target_permission
    WHERE target_permission.module_id = @target_id
      AND target_permission.role_id = merged.role_id
      AND (target_permission.company_id = merged.company_id
           OR (target_permission.company_id IS NULL AND merged.company_id IS NULL))
);

DELETE permission
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
WHERE module_row.module_code IN
      ('CANDIDATES_APPLICANTS', 'INTERVIEWS', 'JOB_OFFERS', 'RECRUITMENT_RECORDS');

UPDATE dbo.modules
SET parent_module_id = @recruitment_id,
    module_name = N'Recruitment Management',
    route_slug = 'recruitment-management',
    description = N'Manage vacancies, applicants, interviews, offers, and onboarding in one connected workflow.',
    sort_order = 1,
    supports_create = 1,
    supports_edit = 1,
    supports_delete = 1,
    supports_approve = 1,
    supports_export = 1,
    is_sensitive = 1,
    is_active = 1,
    deleted_at = NULL,
    updated_at = sysdatetimeoffset()
WHERE id = @target_id;

UPDATE dbo.modules
SET is_active = 0,
    deleted_at = COALESCE(deleted_at, sysdatetimeoffset()),
    updated_at = sysdatetimeoffset()
WHERE module_code IN ('CANDIDATES_APPLICANTS', 'INTERVIEWS', 'JOB_OFFERS', 'RECRUITMENT_RECORDS')
  AND (deleted_at IS NULL OR is_active = 1);

COMMIT TRANSACTION;

SELECT module_code, module_name, route_slug, is_active, deleted_at
FROM dbo.modules
WHERE module_code IN
      ('JOB_VACANCIES', 'CANDIDATES_APPLICANTS', 'INTERVIEWS', 'JOB_OFFERS', 'RECRUITMENT_RECORDS')
ORDER BY sort_order, module_code;

PRINT 'Recruitment navigation consolidated into Recruitment Management.';
GO
