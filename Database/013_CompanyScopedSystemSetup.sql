/*
    Company-scoped System Setup.

    Module definitions and role definitions remain global technical metadata.
    The settings and role/module grants that determine each company's behaviour
    are isolated by company_id. Existing global rows remain as safe templates.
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

IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 53000, 'dbo.role_module_permissions is missing. Run the baseline schema first.', 1;
IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
    THROW 53001, 'dbo.system_settings is missing. Run 009_SystemParameterSetup.sql first.', 1;
IF OBJECT_ID(N'dbo.companies', N'U') IS NULL
    THROW 53002, 'dbo.companies is missing. Run the baseline schema first.', 1;
GO

IF COL_LENGTH(N'dbo.role_module_permissions', N'company_id') IS NULL
BEGIN
    ALTER TABLE dbo.role_module_permissions ADD company_id bigint NULL;
END;
GO

IF EXISTS
(
    SELECT 1 FROM sys.key_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.role_module_permissions')
      AND name = N'UQ_role_module_permissions'
)
BEGIN
    ALTER TABLE dbo.role_module_permissions DROP CONSTRAINT UQ_role_module_permissions;
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys
    WHERE parent_object_id = OBJECT_ID(N'dbo.role_module_permissions')
      AND name = N'FK_role_module_permissions_company'
)
BEGIN
    ALTER TABLE dbo.role_module_permissions WITH CHECK
        ADD CONSTRAINT FK_role_module_permissions_company
        FOREIGN KEY(company_id) REFERENCES dbo.companies(id);
    ALTER TABLE dbo.role_module_permissions CHECK CONSTRAINT FK_role_module_permissions_company;
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.role_module_permissions')
      AND name = N'UQ_role_module_permissions_global'
)
BEGIN
    CREATE UNIQUE INDEX UQ_role_module_permissions_global
        ON dbo.role_module_permissions(role_id, module_id)
        WHERE company_id IS NULL;
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.role_module_permissions')
      AND name = N'UQ_role_module_permissions_company'
)
BEGIN
    CREATE UNIQUE INDEX UQ_role_module_permissions_company
        ON dbo.role_module_permissions(company_id, role_id, module_id)
        WHERE company_id IS NOT NULL;
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.system_settings')
      AND name = N'UQ_system_settings_company_key'
)
BEGIN
    CREATE UNIQUE INDEX UQ_system_settings_company_key
        ON dbo.system_settings(company_id, setting_key)
        WHERE company_id IS NOT NULL AND deleted_at IS NULL;
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.system_settings')
      AND name = N'UQ_system_settings_global_key'
)
BEGIN
    CREATE UNIQUE INDEX UQ_system_settings_global_key
        ON dbo.system_settings(setting_key)
        WHERE company_id IS NULL AND deleted_at IS NULL;
END;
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

/* Preserve the existing access matrix as the starting point for every current
   company. From this point onward Access Right Setup edits only its company. */
IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'COMPANY_SCOPED_SYSTEM_SETUP_20260929_V1'
)
BEGIN
    INSERT INTO dbo.role_module_permissions
        (company_id, role_id, module_id, can_view, can_create, can_edit,
         can_delete, can_approve, can_export, can_view_sensitive)
    SELECT company_row.id,
           template.role_id,
           template.module_id,
           template.can_view,
           template.can_create,
           template.can_edit,
           template.can_delete,
           template.can_approve,
           template.can_export,
           template.can_view_sensitive
    FROM dbo.companies company_row
    CROSS JOIN dbo.role_module_permissions template
    WHERE company_row.is_active = 1
      AND company_row.deleted_at IS NULL
      AND template.company_id IS NULL
      AND NOT EXISTS
      (
          SELECT 1
          FROM dbo.role_module_permissions existing
          WHERE existing.company_id = company_row.id
            AND existing.role_id = template.role_id
            AND existing.module_id = template.module_id
      );

    INSERT INTO dbo.hrms_setup_versions(version_key)
    VALUES ('COMPANY_SCOPED_SYSTEM_SETUP_20260929_V1');
END;

/* Safe parameters already live in dbo.system_settings. Clone their global
   templates per company; secrets are never selected because templates marked
   sensitive are excluded. DEFAULT_COMPANY is rewritten to its own company. */
INSERT INTO dbo.system_settings
    (company_id, setting_key, value_json, description, is_sensitive, is_active,
     created_at, updated_at, created_by, updated_by, deleted_at)
SELECT company_row.id,
       template.setting_key,
       CASE WHEN template.setting_key = 'parameter.default_company'
            THEN JSON_MODIFY(template.value_json, '$.value', CONVERT(varchar(30), company_row.id))
            ELSE template.value_json END,
       template.description,
       0,
       template.is_active,
       sysdatetimeoffset(),
       NULL,
       NULL,
       NULL,
       NULL
FROM dbo.companies company_row
CROSS JOIN dbo.system_settings template
WHERE company_row.is_active = 1
  AND company_row.deleted_at IS NULL
  AND template.company_id IS NULL
  AND template.deleted_at IS NULL
  AND template.is_sensitive = 0
  AND template.setting_key LIKE 'parameter.%'
  AND NOT EXISTS
  (
      SELECT 1
      FROM dbo.system_settings existing
      WHERE existing.company_id = company_row.id
        AND existing.setting_key = template.setting_key
        AND existing.deleted_at IS NULL
  );

COMMIT TRANSACTION;
GO

PRINT 'Company-scoped System Setup data is ready.';
GO
