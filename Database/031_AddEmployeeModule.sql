/*
    HQ HRMS - Add Employee module (Part A: full employee record, no login account).

    Adds Employee Management > New Employee (GROUP) > Add Employee (PAGE, slug
    add-employee). The module rows are repeatable NOT EXISTS inserts and never
    move or rename existing rows.

    Default rights (HR_MANAGER and SUPER_ADMIN: view + create + view sensitive)
    are applied once, gated by ADD_EMPLOYEE_PERMISSIONS_V1. Access Right Setup
    deletes rows when every box is cleared, so a NOT EXISTS check alone would
    re-grant a right an administrator deliberately revoked on the next rerun.
    No rows are written for SYSTEM_DEVELOPER: SYSTEM_DEVELOPER and SUPER_ADMIN
    are system accounts that the Add Employee page always allows.
    This script never UPDATEs or DELETEs.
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

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL OR OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'workspace_scope') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'data_scope') IS NULL
   OR COL_LENGTH(N'dbo.role_module_permissions', N'company_id') IS NULL
    THROW 55100, 'Module or permission metadata is incomplete. Run 005/013/021 first.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'EMPLOYEE' AND module_type = 'GROUP' AND deleted_at IS NULL)
    THROW 55101, 'The Employee Management group (EMPLOYEE) is missing. Run 005_ModuleSetup.sql first.', 1;
IF EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug = 'add-employee' AND module_code <> 'ADD_EMPLOYEE' AND deleted_at IS NULL)
    THROW 55102, 'Another module already uses the add-employee route slug.', 1;
GO

IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.hrms_setup_versions
    (
        version_key varchar(100) NOT NULL CONSTRAINT PK_hrms_setup_versions PRIMARY KEY,
        applied_at datetimeoffset NOT NULL CONSTRAINT DF_hrms_setup_versions_applied_at DEFAULT sysdatetimeoffset()
    );
END;
GO

BEGIN TRANSACTION;

DECLARE @employee_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMPLOYEE' AND module_type = 'GROUP' AND deleted_at IS NULL
);

/* Sub-group shown as the "New Employee" sidebar heading. Appended as the last
   sibling (Module Setup convention); administrators can reorder it later. */
INSERT INTO dbo.modules
    (module_code, module_name, parent_module_id, description, sort_order, is_active,
     created_at, module_type, route_slug, icon_key,
     supports_create, supports_edit, supports_delete, supports_approve, supports_export,
     is_sensitive, is_system, workspace_scope, data_scope)
SELECT 'EMPLOYEE_NEW_HIRE', N'New Employee', @employee_id,
       N'Pages used to add new employees.',
       (SELECT COUNT(*) FROM dbo.modules child WHERE child.parent_module_id = @employee_id AND child.deleted_at IS NULL) + 1,
       1, sysdatetimeoffset(), 'GROUP', NULL, NULL,
       0, 0, 0, 0, 0,
       0, 1, 'COMPANY', 'COMPANY'
WHERE NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'EMPLOYEE_NEW_HIRE');

DECLARE @group_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMPLOYEE_NEW_HIRE' AND module_type = 'GROUP' AND deleted_at IS NULL
);

IF @group_id IS NOT NULL
BEGIN
    INSERT INTO dbo.modules
        (module_code, module_name, parent_module_id, description, sort_order, is_active,
         created_at, module_type, route_slug, icon_key,
         supports_create, supports_edit, supports_delete, supports_approve, supports_export,
         is_sensitive, is_system, workspace_scope, data_scope)
    SELECT 'ADD_EMPLOYEE', N'Add Employee', @group_id,
           N'Create a complete employee record in one transaction. No login account is created.',
           1, 1, sysdatetimeoffset(), 'PAGE', 'add-employee', NULL,
           1, 0, 0, 0, 0,
           1, 1, 'COMPANY', 'COMPANY'
    WHERE NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'ADD_EMPLOYEE');
END;

DECLARE @page_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'ADD_EMPLOYEE' AND module_type = 'PAGE' AND deleted_at IS NULL
);

/* Default rights, applied once. Existing or administrator-changed rows are
   never overwritten. */
IF @page_id IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'ADD_EMPLOYEE_PERMISSIONS_V1')
BEGIN
    DECLARE @roles TABLE (role_id bigint NOT NULL PRIMARY KEY);
    INSERT INTO @roles (role_id)
    SELECT id FROM dbo.roles
    WHERE role_code IN ('HR_MANAGER', 'SUPER_ADMIN') AND deleted_at IS NULL;

    /* Every active company plus the global template (company_id IS NULL) that
       013 copies into companies created later. */
    DECLARE @targets TABLE (company_id bigint NULL);
    INSERT INTO @targets (company_id)
    SELECT id FROM dbo.companies WHERE is_active = 1 AND deleted_at IS NULL
    UNION ALL
    SELECT NULL;

    INSERT INTO dbo.role_module_permissions
        (company_id, role_id, module_id, can_view, can_create, can_edit, can_delete,
         can_approve, can_export, can_view_sensitive)
    SELECT target.company_id, role_row.role_id, @page_id, 1, 1, 0, 0, 0, 0, 1
    FROM @targets target
    CROSS JOIN @roles role_row
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.role_module_permissions existing
        WHERE existing.role_id = role_row.role_id
          AND existing.module_id = @page_id
          AND ((target.company_id IS NULL AND existing.company_id IS NULL) OR existing.company_id = target.company_id)
    );

    /* Close the visible branch upward (same walk as 008): every (scope, role)
       that can view the page also needs view on New Employee and Employee
       Management, otherwise the sidebar cannot render the link. */
    ;WITH ancestor_walk AS
    (
        SELECT page_row.id, page_row.parent_module_id
        FROM dbo.modules page_row
        WHERE page_row.id = @page_id
        UNION ALL
        SELECT parent.id, parent.parent_module_id
        FROM ancestor_walk walk
        JOIN dbo.modules parent ON parent.id = walk.parent_module_id
    )
    INSERT INTO dbo.role_module_permissions
        (company_id, role_id, module_id, can_view, can_create, can_edit, can_delete,
         can_approve, can_export, can_view_sensitive)
    SELECT DISTINCT grant_row.company_id, grant_row.role_id, ancestor.id, 1, 0, 0, 0, 0, 0, 0
    FROM dbo.role_module_permissions grant_row
    JOIN @roles role_row ON role_row.role_id = grant_row.role_id
    CROSS JOIN ancestor_walk walk
    JOIN dbo.modules ancestor ON ancestor.id = walk.id
    WHERE grant_row.module_id = @page_id
      AND grant_row.can_view = 1
      AND ancestor.id <> @page_id
      AND ancestor.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.role_id = grant_row.role_id
            AND existing.module_id = ancestor.id
            AND ((grant_row.company_id IS NULL AND existing.company_id IS NULL) OR existing.company_id = grant_row.company_id)
      );

    INSERT INTO dbo.hrms_setup_versions (version_key) VALUES ('ADD_EMPLOYEE_PERMISSIONS_V1');
END;

COMMIT TRANSACTION;
GO

PRINT 'Add Employee module and default permissions are ready.';
GO
