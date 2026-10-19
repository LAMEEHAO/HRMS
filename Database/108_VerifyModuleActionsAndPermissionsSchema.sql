/*
    HQ HRMS - Migration 108: Verify Module Actions and Role Action Permissions Schema
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF DB_NAME() <> 'HRMS'
    THROW 55401, 'Run this verification against HRMS.', 1;
GO

IF OBJECT_ID('dbo.seq_module_actions', 'SO') IS NULL
    THROW 55402, 'dbo.seq_module_actions sequence is missing.', 1;

IF OBJECT_ID('dbo.seq_role_module_action_permissions', 'SO') IS NULL
    THROW 55403, 'dbo.seq_role_module_action_permissions sequence is missing.', 1;

IF OBJECT_ID('dbo.module_actions', 'U') IS NULL
    THROW 55404, 'dbo.module_actions table is missing.', 1;

IF OBJECT_ID('dbo.role_module_action_permissions', 'U') IS NULL
    THROW 55405, 'dbo.role_module_action_permissions table is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'MODULE_ACTIONS_SCHEMA_V1')
    THROW 55406, 'MODULE_ACTIONS_SCHEMA_V1 version key is missing from dbo.hrms_setup_versions.', 1;

PRINT 'Migration 108 verification passed: dbo.module_actions and dbo.role_module_action_permissions verified.';
GO
