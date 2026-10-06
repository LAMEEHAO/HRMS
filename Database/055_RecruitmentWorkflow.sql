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

IF OBJECT_ID('dbo.seq_application_status_history','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_application_status_history AS bigint START WITH 1');
IF OBJECT_ID('dbo.application_status_history','U') IS NULL
CREATE TABLE dbo.application_status_history (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_application_status_history) PRIMARY KEY,
 application_id bigint NOT NULL REFERENCES dbo.job_applications(id), offer_id bigint NULL REFERENCES dbo.job_offers(id), old_status nvarchar(40) NOT NULL, new_status nvarchar(40) NOT NULL, reason nvarchar(2000) NULL, actor_kind nvarchar(30) NOT NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_job_requisitions','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_job_requisitions AS bigint START WITH 1');
IF OBJECT_ID('dbo.job_requisitions','U') IS NULL
CREATE TABLE dbo.job_requisitions (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_job_requisitions) PRIMARY KEY,
 company_id bigint NOT NULL REFERENCES dbo.companies(id), requisition_no nvarchar(100) NOT NULL, department_id bigint NOT NULL REFERENCES dbo.departments(id), position_id bigint NOT NULL REFERENCES dbo.positions(id), requested_by_employee_id bigint NOT NULL REFERENCES dbo.employees(id), headcount int NOT NULL CHECK(headcount > 0), reason_id bigint NOT NULL REFERENCES dbo.reference_values(id), justification nvarchar(2000) NOT NULL, target_start_date date NULL, status_id bigint NOT NULL REFERENCES dbo.reference_values(id), approval_levels int NOT NULL DEFAULT 1 CHECK(approval_levels IN (1,2)), first_approver_id bigint NULL REFERENCES dbo.users(id), second_approver_id bigint NULL REFERENCES dbo.users(id),
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_job_requisition_approvals','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_job_requisition_approvals AS bigint START WITH 1');
IF OBJECT_ID('dbo.job_requisition_approvals','U') IS NULL
CREATE TABLE dbo.job_requisition_approvals (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_job_requisition_approvals) PRIMARY KEY,
 requisition_id bigint NOT NULL REFERENCES dbo.job_requisitions(id), level_no int NOT NULL, approver_user_id bigint NOT NULL REFERENCES dbo.users(id), decision nvarchar(30) NOT NULL, comment nvarchar(2000) NULL, decided_at datetimeoffset NOT NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_job_postings','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_job_postings AS bigint START WITH 1');
IF OBJECT_ID('dbo.job_postings','U') IS NULL
CREATE TABLE dbo.job_postings (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_job_postings) PRIMARY KEY,
 vacancy_id bigint NOT NULL REFERENCES dbo.job_vacancies(id), platform_id bigint NOT NULL REFERENCES dbo.reference_values(id), ad_url nvarchar(1000) NULL, posted_date date NOT NULL, expiry_date date NULL, status nvarchar(30) NOT NULL, notes nvarchar(2000) NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_interview_feedback','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_interview_feedback AS bigint START WITH 1');
IF OBJECT_ID('dbo.interview_feedback','U') IS NULL
CREATE TABLE dbo.interview_feedback (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_interview_feedback) PRIMARY KEY,
 interview_id bigint NOT NULL REFERENCES dbo.application_interviews(id), interviewer_employee_id bigint NOT NULL REFERENCES dbo.employees(id), overall_score int NOT NULL CHECK(overall_score BETWEEN 1 AND 5), recommendation_id bigint NOT NULL REFERENCES dbo.reference_values(id), strengths nvarchar(2000) NULL, concerns nvarchar(2000) NULL, comments nvarchar(2000) NULL, submitted_at datetimeoffset NOT NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_application_decisions','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_application_decisions AS bigint START WITH 1');
IF OBJECT_ID('dbo.application_decisions','U') IS NULL
CREATE TABLE dbo.application_decisions (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_application_decisions) PRIMARY KEY,
 application_id bigint NOT NULL REFERENCES dbo.job_applications(id), interview_id bigint NULL REFERENCES dbo.application_interviews(id), decision_id bigint NOT NULL REFERENCES dbo.reference_values(id), reason nvarchar(2000) NULL, decided_by_user_id bigint NOT NULL REFERENCES dbo.users(id), decided_at datetimeoffset NOT NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_application_invitations','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_application_invitations AS bigint START WITH 1');
IF OBJECT_ID('dbo.application_invitations','U') IS NULL
CREATE TABLE dbo.application_invitations (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_application_invitations) PRIMARY KEY,
 application_id bigint NOT NULL REFERENCES dbo.job_applications(id), offer_id bigint NULL REFERENCES dbo.job_offers(id), purpose nvarchar(30) NOT NULL, token_hash varbinary(32) NOT NULL, expires_at datetimeoffset NOT NULL, consumed_at datetimeoffset NULL, revoked_at datetimeoffset NULL, last_sent_at datetimeoffset NULL, draft_ciphertext varbinary(max) NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_email_outbox','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_email_outbox AS bigint START WITH 1');
IF OBJECT_ID('dbo.email_outbox','U') IS NULL
CREATE TABLE dbo.email_outbox (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_email_outbox) PRIMARY KEY,
 company_id bigint NOT NULL REFERENCES dbo.companies(id), application_id bigint NULL REFERENCES dbo.job_applications(id), template_code nvarchar(60) NOT NULL, payload varbinary(max) NOT NULL, status nvarchar(30) NOT NULL, attempts int NOT NULL DEFAULT 0, last_error nvarchar(500) NULL, next_attempt_at datetimeoffset NOT NULL, sent_at datetimeoffset NULL, deduplication_key nvarchar(200) NOT NULL,
 created_at datetimeoffset NOT NULL, created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL, updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);
IF COL_LENGTH('dbo.job_vacancies','requisition_id') IS NULL ALTER TABLE dbo.job_vacancies ADD requisition_id bigint NULL REFERENCES dbo.job_requisitions(id);
IF COL_LENGTH('dbo.job_vacancies','employment_type_id') IS NULL ALTER TABLE dbo.job_vacancies ADD employment_type_id bigint NULL REFERENCES dbo.reference_values(id);
IF COL_LENGTH('dbo.job_vacancies','branch_id') IS NULL ALTER TABLE dbo.job_vacancies ADD branch_id bigint NULL REFERENCES dbo.branches(id);
IF COL_LENGTH('dbo.job_vacancies','salary_minimum') IS NULL ALTER TABLE dbo.job_vacancies ADD salary_minimum decimal(14,2) NULL;
IF COL_LENGTH('dbo.job_vacancies','salary_maximum') IS NULL ALTER TABLE dbo.job_vacancies ADD salary_maximum decimal(14,2) NULL;
IF COL_LENGTH('dbo.job_vacancies','requirements') IS NULL ALTER TABLE dbo.job_vacancies ADD requirements nvarchar(4000) NULL;
IF COL_LENGTH('dbo.job_vacancies','override_reason') IS NULL ALTER TABLE dbo.job_vacancies ADD override_reason nvarchar(2000) NULL;
IF COL_LENGTH('dbo.job_applications','rejection_reason') IS NULL ALTER TABLE dbo.job_applications ADD rejection_reason nvarchar(2000) NULL;
IF COL_LENGTH('dbo.job_offers','approved_by') IS NULL ALTER TABLE dbo.job_offers ADD approved_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.job_offers','approved_at') IS NULL ALTER TABLE dbo.job_offers ADD approved_at datetimeoffset NULL;
IF COL_LENGTH('dbo.job_offers','salary_override') IS NULL ALTER TABLE dbo.job_offers ADD salary_override bit NOT NULL DEFAULT 0;
IF COL_LENGTH('dbo.job_offers','override_reason') IS NULL ALTER TABLE dbo.job_offers ADD override_reason nvarchar(2000) NULL;
IF COL_LENGTH('dbo.application_interviews','decision_due_date') IS NULL ALTER TABLE dbo.application_interviews ADD decision_due_date date NULL;
IF COL_LENGTH('dbo.application_interviews','feedback_locked_at') IS NULL ALTER TABLE dbo.application_interviews ADD feedback_locked_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviews','calendar_sequence') IS NULL ALTER TABLE dbo.application_interviews ADD calendar_sequence int NOT NULL DEFAULT 0;
COMMIT;
GO
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_invitations') AND name='UX_recruitment_invitation_hash') CREATE UNIQUE INDEX UX_recruitment_invitation_hash ON dbo.application_invitations(token_hash);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.email_outbox') AND name='UX_recruitment_mail_dedup') CREATE UNIQUE INDEX UX_recruitment_mail_dedup ON dbo.email_outbox(deduplication_key);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.interview_feedback') AND name='UX_interview_feedback_employee') CREATE UNIQUE INDEX UX_interview_feedback_employee ON dbo.interview_feedback(interview_id,interviewer_employee_id) WHERE deleted_at IS NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.job_requisition_approvals') AND name='UX_requisition_approval_level') CREATE UNIQUE INDEX UX_requisition_approval_level ON dbo.job_requisition_approvals(requisition_id,level_no) WHERE deleted_at IS NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_status_history') AND name='IX_application_history') CREATE INDEX IX_application_history ON dbo.application_status_history(application_id,created_at);
