/*
    HQ HRMS - Company context and Company Access Setup registration.

    The core company-access schema is part of 002_BaselineSchema.sql. This
    repeatable script deliberately reuses dbo.user_company_access and
    dbo.roles.is_cross_company; it does not create a second access table.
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

IF OBJECT_ID(N'dbo.user_company_access', N'U') IS NULL
    THROW 52900, 'dbo.user_company_access is missing. Run 002_BaselineSchema.sql first.', 1;
IF COL_LENGTH(N'dbo.roles', N'is_cross_company') IS NULL
    THROW 52901, 'dbo.roles.is_cross_company is missing. Run 002_BaselineSchema.sql first.', 1;
IF COL_LENGTH(N'dbo.modules', N'route_slug') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'supports_create') IS NULL
    THROW 52902, 'The module metadata is incomplete. Run 005_ModuleSetup.sql first.', 1;
IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 52903, 'dbo.role_module_permissions is missing. Run 002_BaselineSchema.sql first.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'IT_SETUP' AND deleted_at IS NULL)
    THROW 52904, 'IT Setup is missing. Run 005_ModuleSetup.sql first.', 1;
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

DECLARE @it_setup_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'IT_SETUP' AND deleted_at IS NULL
);

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'COMPANY_ACCESS_SETUP')
BEGIN
    INSERT INTO dbo.modules
        (module_code, module_name, parent_module_id, description, sort_order, is_active,
         created_at, module_type, route_slug, icon_key,
         supports_create, supports_edit, supports_delete, supports_approve, supports_export,
         is_sensitive, is_system)
    VALUES
        ('COMPANY_ACCESS_SETUP', N'Company Access Setup', @it_setup_id,
         N'Control role-wide company scope, user company assignments, and the default company selected at sign-in.',
         6, 1, sysdatetimeoffset(), 'PAGE', 'company-access-setup', 'company-access',
         1, 1, 1, 0, 0, 1, 1);
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET module_name = N'Company Access Setup',
        parent_module_id = @it_setup_id,
        description = N'Control role-wide company scope, user company assignments, and the default company selected at sign-in.',
        sort_order = 6,
        is_active = 1,
        module_type = 'PAGE',
        route_slug = 'company-access-setup',
        icon_key = 'company-access',
        supports_create = 1,
        supports_edit = 1,
        supports_delete = 1,
        supports_approve = 0,
        supports_export = 0,
        is_sensitive = 1,
        is_system = 1,
        deleted_at = NULL,
        updated_at = sysdatetimeoffset()
    WHERE module_code = 'COMPANY_ACCESS_SETUP';
END;

DECLARE @company_access_module_id bigint =
(
    SELECT id FROM dbo.modules WHERE module_code = 'COMPANY_ACCESS_SETUP'
);

/* Seed only once. Later Access Right Setup changes remain authoritative. */
IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'COMPANY_CONTEXT_20260929_V1'
)
BEGIN
    INSERT INTO dbo.role_module_permissions
        (role_id, module_id, can_view, can_create, can_edit, can_delete,
         can_approve, can_export, can_view_sensitive)
    SELECT role_row.id, @company_access_module_id,
           1, 1, 1, 1, 0, 0, 1
    FROM dbo.roles role_row
    WHERE role_row.role_code IN ('SYSTEM_DEVELOPER', 'SUPER_ADMIN')
      AND role_row.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions permission
          WHERE permission.role_id = role_row.id
            AND permission.module_id = @company_access_module_id
      );

    INSERT INTO dbo.hrms_setup_versions(version_key)
    VALUES ('COMPANY_CONTEXT_20260929_V1');
END;

COMMIT TRANSACTION;
GO
