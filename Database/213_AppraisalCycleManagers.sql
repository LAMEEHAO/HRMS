SET XACT_ABORT ON;
SET NOCOUNT ON;

IF OBJECT_ID('dbo.kpi_workflow_migrations', 'U') IS NULL RETURN;

IF COL_LENGTH('dbo.appraisal_cycles', 'cycle_managers_json') IS NULL
    ALTER TABLE dbo.appraisal_cycles ADD cycle_managers_json nvarchar(max) NULL
        CONSTRAINT CK_appraisal_cycles_cycle_managers_json CHECK (ISJSON(cycle_managers_json) = 1);
