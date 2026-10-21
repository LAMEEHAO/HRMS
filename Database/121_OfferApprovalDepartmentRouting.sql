/* Add department_id to approval_workflow_definitions for offer approval department routing */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55991, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

IF COL_LENGTH('dbo.approval_workflow_definitions', 'department_id') IS NULL
BEGIN
    ALTER TABLE dbo.approval_workflow_definitions
    ADD department_id BIGINT NULL REFERENCES dbo.departments(id);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.approval_workflow_definitions') AND name = 'IX_approval_workflow_definitions_company_dept')
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX IX_approval_workflow_definitions_company_dept
    ON dbo.approval_workflow_definitions (company_id, department_id, process_code, is_active, deleted_at);');
END;

COMMIT TRANSACTION;
