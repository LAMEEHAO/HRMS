/* Read-only verification for Recruitment Phase 1. */
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55410, 'Expected HRMS database.', 1;

IF COL_LENGTH('dbo.job_vacancies', 'target_start_date') IS NULL
    THROW 55411, 'job_vacancies.target_start_date is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.job_vacancies') AND name = N'IX_job_vacancies_requisition')
    THROW 55412, 'The vacancy requisition allocation index is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.job_requisitions') AND name = N'IX_job_requisitions_visibility')
    THROW 55413, 'The requisition visibility index is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_PHASE_ONE_V1')
    THROW 55414, 'Recruitment Phase 1 setup marker is missing.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('HIRING_REQUESTS', 'MY_INTERVIEWS', 'INTERNAL_JOB_VACANCIES', 'DEPARTMENT_VACANCIES')
      AND (is_active <> 0 OR deleted_at IS NULL)
)
    THROW 55415, 'A retired duplicate Recruitment page is active.', 1;

PRINT 'Recruitment Phase 1 schema and consolidated navigation verified.';
