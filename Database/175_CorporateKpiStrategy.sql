SET NOCOUNT ON;
SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'ApproveCorporateKpiStrategy')), 0) <> 1
    THROW 56940, 'Explicit Corporate KPI strategy approval is required.', 1;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56941, 'Unexpected database; verify target.', 1;

BEGIN TRY
BEGIN TRANSACTION;
IF COL_LENGTH(N'dbo.appraisal_goals', N'archived_at') IS NULL
    ALTER TABLE dbo.appraisal_goals ADD archived_at datetimeoffset(7) NULL;
IF COL_LENGTH(N'dbo.appraisal_goal_versions', N'rollup_mode') IS NULL
    ALTER TABLE dbo.appraisal_goal_versions ADD rollup_mode nvarchar(10) NOT NULL
        CONSTRAINT DF_appraisal_goal_versions_rollup DEFAULT N'MANUAL'
        CONSTRAINT CK_appraisal_goal_versions_rollup CHECK (rollup_mode IN (N'MANUAL', N'SUM', N'RATE'));
IF OBJECT_ID(N'dbo.appraisal_kpi_measurements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.appraisal_kpi_measurements (
        id bigint IDENTITY PRIMARY KEY,
        goal_version_id bigint NOT NULL REFERENCES dbo.appraisal_goal_versions(id),
        actual decimal(18,6) NULL,
        numerator decimal(18,6) NULL,
        denominator decimal(18,6) NULL,
        recorded_at datetimeoffset(7) NOT NULL,
        recorded_by bigint NOT NULL REFERENCES dbo.users(id),
        CONSTRAINT CK_appraisal_kpi_measurements_values CHECK (
            (actual IS NULL OR actual >= 0) AND (
                (numerator IS NULL AND denominator IS NULL) OR
                (numerator IS NOT NULL AND denominator IS NOT NULL AND numerator >= 0 AND denominator > 0 AND numerator <= denominator)
            )
        )
    );
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.appraisal_kpi_measurements')
    AND name = N'IX_appraisal_kpi_measurements_version')
    EXEC(N'CREATE INDEX IX_appraisal_kpi_measurements_version ON dbo.appraisal_kpi_measurements(goal_version_id, id DESC)');
COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
