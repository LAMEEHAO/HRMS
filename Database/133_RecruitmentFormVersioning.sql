/*
    HQ HRMS - Migration 133: Recruitment Form Versioning
    - Adds form_config_version int NULL to dbo.job_applications
    - Idempotent and guarded
    - Registers RECRUITMENT_FORM_VERSIONING_V1 in dbo.hrms_setup_versions
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55400, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_applications') AND name = 'form_config_version')
BEGIN
    ALTER TABLE dbo.job_applications ADD form_config_version int NULL;
END;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_FORM_VERSIONING_V1')
BEGIN
    INSERT dbo.hrms_setup_versions(version_key) VALUES('RECRUITMENT_FORM_VERSIONING_V1');
END;

COMMIT TRANSACTION;

PRINT 'Recruitment form versioning migration completed successfully.';
