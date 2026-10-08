/* Read-only verification for Recruitment Phase 3. */
SET NOCOUNT ON;
IF DB_NAME() <> 'HRMS' THROW 55450, 'Expected HRMS database.', 1;

IF OBJECT_ID('dbo.applicant_fill_up_forms','U') IS NULL OR OBJECT_ID('dbo.applicant_fill_up_submissions','U') IS NULL
    THROW 55451, 'Employee fill-up tables are missing.', 1;
IF OBJECT_ID('dbo.applicant_emergency_contacts','U') IS NULL
    THROW 55452, 'Applicant emergency contacts table is missing.', 1;
IF COL_LENGTH('dbo.applicant_emergency_contacts','relationship_id') IS NULL
    THROW 55458, 'Applicant emergency relationship mapping is missing.', 1;
IF COL_LENGTH('dbo.applicant_personal_details','preferred_name') IS NULL OR COL_LENGTH('dbo.applicant_personal_details','permanent_address') IS NULL
    THROW 55453, 'Employee fill-up personal profile columns are missing.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.reference_values v JOIN dbo.reference_types t ON t.id=v.reference_type_id
    WHERE t.type_code='APPLICATION_STATUS' AND v.company_id IS NULL AND v.value_code='READY_FOR_INTERVIEW' AND v.is_active=1 AND v.deleted_at IS NULL)
    THROW 55454, 'Ready for Interview application state is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.applicant_fill_up_forms') AND name=N'UX_applicant_fill_up_application')
    THROW 55455, 'Employee fill-up application uniqueness is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.applicant_fill_up_submissions') AND name=N'UX_applicant_fill_up_submission_version')
    THROW 55456, 'Immutable submission version uniqueness is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_EMPLOYEE_FILLUP_V1')
    THROW 55457, 'Recruitment Phase 3 setup marker is missing.', 1;

PRINT 'Recruitment Phase 3 employee fill-up schema verified.';
