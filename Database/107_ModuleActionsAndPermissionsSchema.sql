/*
    HQ HRMS - Migration 107: Module Actions and Role Action Permissions Schema
    - Creates dbo.seq_module_actions and dbo.seq_role_module_action_permissions.
    - Creates table dbo.module_actions (named actions per module).
    - Creates table dbo.role_module_action_permissions (company-scoped and global role action grants).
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
    THROW 55400, 'Run this migration against HRMS.', 1;
GO

BEGIN TRANSACTION;

-- 1. Sequences
IF OBJECT_ID('dbo.seq_module_actions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_module_actions AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.seq_role_module_action_permissions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_role_module_action_permissions AS bigint START WITH 1 INCREMENT BY 1');

-- 2. Table dbo.module_actions
IF OBJECT_ID('dbo.module_actions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.module_actions (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_module_actions) PRIMARY KEY,
        module_id bigint NOT NULL REFERENCES dbo.modules(id),
        action_code nvarchar(100) NOT NULL,
        label nvarchar(200) NOT NULL,
        description nvarchar(500) NULL,
        sort_order int NOT NULL DEFAULT(0),
        is_active bit NOT NULL DEFAULT(1),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        deleted_at datetimeoffset NULL,
        row_version rowversion NOT NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_module_actions_code
        ON dbo.module_actions(module_id, action_code)
        WHERE deleted_at IS NULL;

    CREATE NONCLUSTERED INDEX IX_module_actions_module
        ON dbo.module_actions(module_id, sort_order)
        WHERE deleted_at IS NULL;
END;

-- 3. Table dbo.role_module_action_permissions
IF OBJECT_ID('dbo.role_module_action_permissions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.role_module_action_permissions (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_role_module_action_permissions) PRIMARY KEY,
        company_id bigint NULL REFERENCES dbo.companies(id),
        role_id bigint NOT NULL REFERENCES dbo.roles(id),
        module_action_id bigint NOT NULL REFERENCES dbo.module_actions(id),
        is_allowed bit NOT NULL DEFAULT(1),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        row_version rowversion NOT NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_role_module_action_permissions_company
        ON dbo.role_module_action_permissions(role_id, module_action_id, company_id)
        WHERE company_id IS NOT NULL;

    CREATE UNIQUE NONCLUSTERED INDEX UQ_role_module_action_permissions_null_company
        ON dbo.role_module_action_permissions(role_id, module_action_id)
        WHERE company_id IS NULL;

    CREATE NONCLUSTERED INDEX IX_role_module_action_permissions_lookup
        ON dbo.role_module_action_permissions(role_id, company_id, module_action_id, is_allowed);
END;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'MODULE_ACTIONS_SCHEMA_V1')
BEGIN
    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('MODULE_ACTIONS_SCHEMA_V1');
END;

COMMIT TRANSACTION;

PRINT 'Migration 107 applied successfully: dbo.module_actions and dbo.role_module_action_permissions tables created.';
GO
