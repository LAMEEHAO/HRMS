/* Recruitment Phase 3: secure employee fill-up workflow. Safe to re-run. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55440, 'Expected HRMS database.', 1;

BEGIN TRANSACTION;

DECLARE @applicationTypeId bigint = (SELECT id FROM dbo.reference_types WHERE type_code='APPLICATION_STATUS' AND deleted_at IS NULL);
IF @applicationTypeId IS NULL THROW 55441, 'APPLICATION_STATUS reference type is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.reference_values WHERE reference_type_id=@applicationTypeId AND company_id IS NULL AND value_code='READY_FOR_INTERVIEW')
    INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
    VALUES(@applicationTypeId,NULL,'READY_FOR_INTERVIEW','Ready for Interview',6,1,1,SYSDATETIMEOFFSET());

UPDATE dbo.reference_values SET sort_order=CASE value_code
    WHEN 'INVITED' THEN 1 WHEN 'NEW' THEN 2 WHEN 'SCREENING' THEN 3 WHEN 'SHORTLISTED' THEN 4
    WHEN 'ON_HOLD' THEN 5 WHEN 'READY_FOR_INTERVIEW' THEN 6 WHEN 'INTERVIEW' THEN 7 WHEN 'OFFER' THEN 8
    WHEN 'HIRED' THEN 9 WHEN 'REJECTED' THEN 10 WHEN 'WITHDRAWN' THEN 11 ELSE sort_order END
WHERE reference_type_id=@applicationTypeId AND company_id IS NULL;

IF COL_LENGTH('dbo.applicant_personal_details','preferred_name') IS NULL
    ALTER TABLE dbo.applicant_personal_details ADD preferred_name nvarchar(200) NULL;
IF COL_LENGTH('dbo.applicant_personal_details','permanent_address') IS NULL
    ALTER TABLE dbo.applicant_personal_details ADD permanent_address nvarchar(500) NULL;

IF OBJECT_ID('dbo.seq_applicant_fill_up_forms','SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_applicant_fill_up_forms AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_applicant_fill_up_submissions','SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_applicant_fill_up_submissions AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_applicant_emergency_contacts','SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_applicant_emergency_contacts AS bigint START WITH 1');

IF OBJECT_ID('dbo.applicant_fill_up_forms','U') IS NULL
CREATE TABLE dbo.applicant_fill_up_forms
(
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_applicant_fill_up_forms) PRIMARY KEY,
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    status nvarchar(40) NOT NULL,
    progress_percent int NOT NULL CONSTRAINT DF_applicant_fill_up_progress DEFAULT(0),
    assigned_recruiter_user_id bigint NULL REFERENCES dbo.users(id),
    latest_invitation_id bigint NULL REFERENCES dbo.application_invitations(id),
    current_submission_version int NOT NULL CONSTRAINT DF_applicant_fill_up_version DEFAULT(0),
    correction_reason nvarchar(2000) NULL,
    invited_at datetimeoffset NULL,
    started_at datetimeoffset NULL,
    submitted_at datetimeoffset NULL,
    reviewed_at datetimeoffset NULL,
    ready_at datetimeoffset NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL,
    CONSTRAINT CK_applicant_fill_up_status CHECK(status IN ('FILLUP_INVITED','FILLUP_IN_PROGRESS','FILLUP_SUBMITTED','FILLUP_CORRECTION_REQUIRED','READY_FOR_INTERVIEW')),
    CONSTRAINT CK_applicant_fill_up_progress CHECK(progress_percent BETWEEN 0 AND 100)
);

IF OBJECT_ID('dbo.applicant_fill_up_submissions','U') IS NULL
CREATE TABLE dbo.applicant_fill_up_submissions
(
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_applicant_fill_up_submissions) PRIMARY KEY,
    fill_up_form_id bigint NOT NULL REFERENCES dbo.applicant_fill_up_forms(id),
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    version_no int NOT NULL,
    protected_payload varbinary(max) NOT NULL,
    submitted_at datetimeoffset NOT NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL,
    CONSTRAINT CK_applicant_fill_up_submission_version CHECK(version_no > 0)
);

IF OBJECT_ID('dbo.applicant_emergency_contacts','U') IS NULL
CREATE TABLE dbo.applicant_emergency_contacts
(
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_applicant_emergency_contacts) PRIMARY KEY,
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    contact_name nvarchar(200) NOT NULL,
    relationship nvarchar(100) NOT NULL,
    relationship_id bigint NULL REFERENCES dbo.reference_values(id),
    contact_no nvarchar(50) NOT NULL,
    email nvarchar(320) NULL,
    is_primary bit NOT NULL CONSTRAINT DF_applicant_emergency_primary DEFAULT(0),
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF COL_LENGTH('dbo.applicant_emergency_contacts','relationship_id') IS NULL
    ALTER TABLE dbo.applicant_emergency_contacts ADD relationship_id bigint NULL REFERENCES dbo.reference_values(id);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.applicant_fill_up_forms') AND name=N'UX_applicant_fill_up_application')
    CREATE UNIQUE INDEX UX_applicant_fill_up_application ON dbo.applicant_fill_up_forms(application_id) WHERE deleted_at IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.applicant_fill_up_forms') AND name=N'IX_applicant_fill_up_workspace')
    CREATE INDEX IX_applicant_fill_up_workspace ON dbo.applicant_fill_up_forms(status,submitted_at,updated_at DESC) WHERE deleted_at IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.applicant_fill_up_submissions') AND name=N'UX_applicant_fill_up_submission_version')
    CREATE UNIQUE INDEX UX_applicant_fill_up_submission_version ON dbo.applicant_fill_up_submissions(fill_up_form_id,version_no) WHERE deleted_at IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.applicant_emergency_contacts') AND name=N'IX_applicant_emergency_application')
    CREATE INDEX IX_applicant_emergency_application ON dbo.applicant_emergency_contacts(application_id) WHERE deleted_at IS NULL;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_EMPLOYEE_FILLUP_V1')
    INSERT dbo.hrms_setup_versions(version_key,applied_at) VALUES('RECRUITMENT_EMPLOYEE_FILLUP_V1',SYSUTCDATETIME());

COMMIT TRANSACTION;
PRINT 'Recruitment Phase 3 employee fill-up schema is ready.';
