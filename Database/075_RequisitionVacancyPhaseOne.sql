/* Phase 1 requisition-to-vacancy schema additions. Safe to re-run. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55400, 'Expected HRMS database.', 1;

BEGIN TRANSACTION;

IF COL_LENGTH('dbo.job_vacancies', 'target_start_date') IS NULL
    ALTER TABLE dbo.job_vacancies ADD target_start_date date NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.job_vacancies') AND name = N'IX_job_vacancies_requisition')
    CREATE INDEX IX_job_vacancies_requisition
        ON dbo.job_vacancies(requisition_id, deleted_at)
        INCLUDE (openings, status_id, company_id);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.job_requisitions') AND name = N'IX_job_requisitions_visibility')
    CREATE INDEX IX_job_requisitions_visibility
        ON dbo.job_requisitions(company_id, created_by, first_approver_id, second_approver_id, deleted_at)
        INCLUDE (status_id, headcount, position_id);

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_PHASE_ONE_V1')
    INSERT dbo.hrms_setup_versions(version_key, applied_at)
    VALUES ('RECRUITMENT_PHASE_ONE_V1', SYSUTCDATETIME());

COMMIT TRANSACTION;

PRINT 'Recruitment Phase 1 requisition-to-vacancy schema is ready.';
