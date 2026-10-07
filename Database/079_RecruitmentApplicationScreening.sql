/* Recruitment Phase 2: public applications and structured screening. Safe to re-run. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55420, 'Expected HRMS database.', 1;

BEGIN TRANSACTION;

DECLARE @applicationTypeId bigint = (SELECT id FROM dbo.reference_types WHERE type_code = 'APPLICATION_STATUS' AND deleted_at IS NULL);
IF @applicationTypeId IS NULL THROW 55421, 'APPLICATION_STATUS reference type is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.reference_values WHERE reference_type_id=@applicationTypeId AND company_id IS NULL AND value_code='SHORTLISTED')
    INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
    VALUES(@applicationTypeId,NULL,'SHORTLISTED','Shortlisted',4,1,1,SYSDATETIMEOFFSET());
IF NOT EXISTS (SELECT 1 FROM dbo.reference_values WHERE reference_type_id=@applicationTypeId AND company_id IS NULL AND value_code='ON_HOLD')
    INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
    VALUES(@applicationTypeId,NULL,'ON_HOLD','On Hold',5,1,1,SYSDATETIMEOFFSET());

UPDATE dbo.reference_values SET sort_order=CASE value_code
    WHEN 'INVITED' THEN 1 WHEN 'NEW' THEN 2 WHEN 'SCREENING' THEN 3 WHEN 'SHORTLISTED' THEN 4
    WHEN 'ON_HOLD' THEN 5 WHEN 'INTERVIEW' THEN 6 WHEN 'OFFER' THEN 7 WHEN 'HIRED' THEN 8
    WHEN 'REJECTED' THEN 9 WHEN 'WITHDRAWN' THEN 10 ELSE sort_order END
WHERE reference_type_id=@applicationTypeId AND company_id IS NULL;

IF COL_LENGTH('dbo.job_applications','cover_note') IS NULL
    ALTER TABLE dbo.job_applications ADD cover_note nvarchar(2000) NULL;
IF COL_LENGTH('dbo.job_applications','shortlisted_at') IS NULL
    ALTER TABLE dbo.job_applications ADD shortlisted_at datetimeoffset NULL;

IF OBJECT_ID('dbo.seq_application_screening_assessments','SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_application_screening_assessments AS bigint START WITH 1');

IF OBJECT_ID('dbo.application_screening_assessments','U') IS NULL
CREATE TABLE dbo.application_screening_assessments
(
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_application_screening_assessments) PRIMARY KEY,
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    overall_rating int NOT NULL CHECK(overall_rating BETWEEN 1 AND 5),
    qualification_match int NOT NULL CHECK(qualification_match BETWEEN 1 AND 5),
    experience_match int NOT NULL CHECK(experience_match BETWEEN 1 AND 5),
    salary_compatibility int NOT NULL CHECK(salary_compatibility BETWEEN 1 AND 5),
    availability_assessment int NOT NULL CHECK(availability_assessment BETWEEN 1 AND 5),
    strengths nvarchar(2000) NULL,
    concerns nvarchar(2000) NULL,
    internal_comments nvarchar(2000) NULL,
    recommendation nvarchar(100) NULL,
    assessed_by_user_id bigint NOT NULL REFERENCES dbo.users(id),
    assessed_at datetimeoffset NOT NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.application_screening_assessments') AND name=N'IX_application_screening_history')
    CREATE INDEX IX_application_screening_history ON dbo.application_screening_assessments(application_id,assessed_at DESC) WHERE deleted_at IS NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.job_applications') AND name=N'IX_job_applications_screening_workspace')
    CREATE INDEX IX_job_applications_screening_workspace
        ON dbo.job_applications(applied_company_id,status_id,vacancy_id,application_date DESC,deleted_at)
        INCLUDE(source_id,applied_position_id,expected_salary,notice_period_days);

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_APPLICATION_SCREENING_V1')
    INSERT dbo.hrms_setup_versions(version_key,applied_at) VALUES('RECRUITMENT_APPLICATION_SCREENING_V1',SYSUTCDATETIME());

COMMIT TRANSACTION;
PRINT 'Recruitment Phase 2 application and screening schema is ready.';
