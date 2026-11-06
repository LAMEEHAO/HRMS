SET NOCOUNT ON;
IF COL_LENGTH(N'dbo.appraisal_goals', N'archived_at') IS NULL
    THROW 56942, 'Corporate KPI archive column is missing.', 1;
IF COL_LENGTH(N'dbo.appraisal_goal_versions', N'rollup_mode') IS NULL
    THROW 56943, 'Corporate KPI rollup column is missing.', 1;
IF OBJECT_ID(N'dbo.appraisal_kpi_measurements', N'U') IS NULL
    THROW 56944, 'Corporate KPI measurements table is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.appraisal_kpi_measurements')
    AND name = N'IX_appraisal_kpi_measurements_version')
    THROW 56945, 'Corporate KPI measurements index is missing.', 1;
