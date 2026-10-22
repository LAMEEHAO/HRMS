/*
    HQ HRMS - Verification 134: Recruitment Form Versioning
    - Verifies form_config_version column on dbo.job_applications
    - Verifies RECRUITMENT_FORM_VERSIONING_V1 version key in dbo.hrms_setup_versions
*/
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55400, 'Expected HRMS or a disposable HRMS test database.', 1;

IF COL_LENGTH('dbo.job_applications', 'form_config_version') IS NULL
    THROW 55401, 'dbo.job_applications.form_config_version column is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_FORM_VERSIONING_V1')
    THROW 55402, 'RECRUITMENT_FORM_VERSIONING_V1 version key missing in dbo.hrms_setup_versions.', 1;

PRINT 'Recruitment form versioning verification passed.';
