/* Read-only verification for Recruitment Phase 2. */
SET NOCOUNT ON;
IF DB_NAME() <> 'HRMS' THROW 55430, 'Expected HRMS database.', 1;

IF COL_LENGTH('dbo.job_applications','cover_note') IS NULL OR COL_LENGTH('dbo.job_applications','shortlisted_at') IS NULL
    THROW 55431, 'Phase 2 application columns are missing.', 1;
IF OBJECT_ID('dbo.application_screening_assessments','U') IS NULL
    THROW 55432, 'Screening assessments table is missing.', 1;
IF (SELECT COUNT(*) FROM dbo.reference_values v JOIN dbo.reference_types t ON t.id=v.reference_type_id
    WHERE t.type_code='APPLICATION_STATUS' AND v.company_id IS NULL AND v.value_code IN ('SHORTLISTED','ON_HOLD') AND v.is_active=1 AND v.deleted_at IS NULL) <> 2
    THROW 55433, 'Shortlisted / On Hold application states are missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.application_screening_assessments') AND name=N'IX_application_screening_history')
    THROW 55434, 'Screening history index is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.job_applications') AND name=N'IX_job_applications_screening_workspace')
    THROW 55435, 'Screening workspace index is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_APPLICATION_SCREENING_V1')
    THROW 55436, 'Recruitment Phase 2 setup marker is missing.', 1;

PRINT 'Recruitment Phase 2 schema verified.';
