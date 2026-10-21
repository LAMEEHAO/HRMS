SET NOCOUNT ON;

IF COL_LENGTH('dbo.approval_workflow_definitions', 'department_id') IS NULL
    THROW 55992, 'department_id column missing on approval_workflow_definitions.', 1;

PRINT 'Migration 121 verified: department_id column exists on dbo.approval_workflow_definitions.';
