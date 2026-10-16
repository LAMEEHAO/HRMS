/*
    HQ HRMS - Migration 105: 3-Step Pre-Hire Information Form, HR Account Transfer & Orientation/Onboarding Tasks
    1. Extends dbo.applicant_statutory_info with bank_id, account_holder_name, encrypted_bank_account_no,
       bank_account_no_last4, and prehire_submitted_at.
    2. Creates dbo.seq_applicant_dependents and dbo.applicant_dependents to store candidate family/dependants
       submitted on the PREHIRE form before HR converts the candidate to an employee.
    3. Extends dbo.onboarding_cases with dependants_reviewed.
    4. Updates Stage 3 in dbo.onboarding_stage_definitions to 'Orientation & Onboarding Tasks'.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
SET ANSI_PADDING ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRANSACTION;

-- 1. Extend dbo.applicant_statutory_info with pre-hire bank columns and submission timestamp
IF COL_LENGTH('dbo.applicant_statutory_info', 'bank_id') IS NULL
    ALTER TABLE dbo.applicant_statutory_info ADD bank_id bigint NULL REFERENCES dbo.reference_values(id);

IF COL_LENGTH('dbo.applicant_statutory_info', 'account_holder_name') IS NULL
    ALTER TABLE dbo.applicant_statutory_info ADD account_holder_name nvarchar(200) NULL;

IF COL_LENGTH('dbo.applicant_statutory_info', 'encrypted_bank_account_no') IS NULL
    ALTER TABLE dbo.applicant_statutory_info ADD encrypted_bank_account_no varbinary(max) NULL;

IF COL_LENGTH('dbo.applicant_statutory_info', 'bank_account_no_last4') IS NULL
    ALTER TABLE dbo.applicant_statutory_info ADD bank_account_no_last4 nchar(4) NULL;

IF COL_LENGTH('dbo.applicant_statutory_info', 'prehire_submitted_at') IS NULL
    ALTER TABLE dbo.applicant_statutory_info ADD prehire_submitted_at datetimeoffset NULL;

-- 2. Create dbo.seq_applicant_dependents and dbo.applicant_dependents for Family / Dependants on PREHIRE form
IF OBJECT_ID('dbo.seq_applicant_dependents', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_applicant_dependents AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.applicant_dependents', 'U') IS NULL
CREATE TABLE dbo.applicant_dependents (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_applicant_dependents) PRIMARY KEY,
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    full_name nvarchar(200) NOT NULL,
    relationship_id bigint NULL REFERENCES dbo.reference_values(id),
    date_of_birth date NULL,
    encrypted_ic_or_passport varbinary(max) NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.applicant_dependents') AND name = N'IX_applicant_dependents_application')
    CREATE INDEX IX_applicant_dependents_application ON dbo.applicant_dependents(application_id) WHERE deleted_at IS NULL;

-- 3. Extend dbo.onboarding_cases with dependants_reviewed
IF COL_LENGTH('dbo.onboarding_cases', 'dependants_reviewed') IS NULL
    ALTER TABLE dbo.onboarding_cases ADD dependants_reviewed bit NOT NULL CONSTRAINT DF_onboarding_cases_dependants_reviewed DEFAULT(0) WITH VALUES;

EXEC(N'UPDATE dbo.onboarding_cases SET dependants_reviewed = 1 WHERE completed_at IS NOT NULL AND dependants_reviewed = 0;');

-- 4. Rename Stage 3 ('ORIENTATION') to 'Orientation & Onboarding Tasks'
IF OBJECT_ID('dbo.onboarding_stage_definitions', 'U') IS NOT NULL
BEGIN
    UPDATE dbo.onboarding_stage_definitions
    SET stage_name = N'Orientation & Onboarding Tasks',
        description = N'Company orientation, departmental induction, and remaining onboarding checklist tasks.',
        updated_at = SYSDATETIMEOFFSET()
    WHERE stage_code = 'ORIENTATION' AND deleted_at IS NULL;

    UPDATE dbo.onboarding_task_templates
    SET task_name = N'Orientation & onboarding tasks',
        description = N'Conduct company policies induction, departmental orientation, and complete remaining onboarding tasks.',
        updated_at = SYSDATETIMEOFFSET()
    WHERE task_code = 'ORIENTATION' AND deleted_at IS NULL;
END

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
AND NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_THREE_STEP_ONBOARDING_V1')
    INSERT INTO dbo.hrms_setup_versions(version_key, applied_at) VALUES ('RECRUITMENT_THREE_STEP_ONBOARDING_V1', SYSUTCDATETIME());

COMMIT TRANSACTION;
PRINT 'Migration 105: 3-Step Pre-Hire & Onboarding workflow schema applied successfully.';
