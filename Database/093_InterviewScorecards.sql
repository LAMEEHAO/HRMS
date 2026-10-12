-- Deploy with the interview application release after testing on a disposable database.
-- No historical ratings are generated or changed. Old application binaries cannot write
-- drafts: do not roll back the application independently after structured drafts exist.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
SET ANSI_PADDING ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%' AND COALESCE(TRY_CONVERT(int,SESSION_CONTEXT(N'HRMS_InterviewSchemaApproved')),0) <> 1
    THROW 51000, 'Explicit deployment approval is required. Set HRMS_InterviewSchemaApproved in this session only after approval.', 1;
IF OBJECT_ID('dbo.interview_feedback','U') IS NULL OR COL_LENGTH('dbo.application_interviews','archived_at') IS NULL
    THROW 51001, 'Apply the existing recruitment and archive prerequisites first.', 1;
IF EXISTS(SELECT application_id,round_no FROM dbo.application_interviews WHERE deleted_at IS NULL GROUP BY application_id,round_no HAVING COUNT(*)>1)
    THROW 51002, 'Duplicate live interview rounds require manual review. No rows were changed.', 1;
IF EXISTS(SELECT interview_id,interviewer_employee_id FROM dbo.application_interviewers WHERE deleted_at IS NULL AND interviewer_employee_id IS NOT NULL GROUP BY interview_id,interviewer_employee_id HAVING COUNT(*)>1)
    THROW 51003, 'Duplicate active panel assignments require manual review. No rows were changed.', 1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.seq_interview_scorecard_templates','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_interview_scorecard_templates AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_interview_feedback_revisions','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_interview_feedback_revisions AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_interview_events','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_interview_events AS bigint START WITH 1');
IF OBJECT_ID('dbo.interview_scorecard_templates','U') IS NULL
CREATE TABLE dbo.interview_scorecard_templates(
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_interview_scorecard_templates) PRIMARY KEY,
 company_id bigint NOT NULL REFERENCES dbo.companies(id), name nvarchar(150) NOT NULL,
 position_id bigint NULL REFERENCES dbo.positions(id), vacancy_id bigint NULL REFERENCES dbo.job_vacancies(id), round_no int NULL CHECK(round_no BETWEEN 1 AND 100),
 is_active bit NOT NULL DEFAULT(1), criteria_json nvarchar(max) NOT NULL CHECK(ISJSON(criteria_json)=1),
 created_at datetimeoffset NOT NULL,created_by bigint NULL REFERENCES dbo.users(id),updated_at datetimeoffset NULL,updated_by bigint NULL REFERENCES dbo.users(id),deleted_at datetimeoffset NULL,row_version rowversion NOT NULL
);
IF OBJECT_ID('dbo.interview_feedback_revisions','U') IS NULL
CREATE TABLE dbo.interview_feedback_revisions(
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_interview_feedback_revisions) PRIMARY KEY,
 feedback_id bigint NOT NULL REFERENCES dbo.interview_feedback(id),revision int NOT NULL,
 submission_ciphertext varbinary(max) NOT NULL,reason nvarchar(2000) NOT NULL,
 created_at datetimeoffset NOT NULL,created_by bigint NULL REFERENCES dbo.users(id),
 CONSTRAINT UX_interview_feedback_revision UNIQUE(feedback_id,revision)
);
IF OBJECT_ID('dbo.interview_events','U') IS NULL
CREATE TABLE dbo.interview_events(
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_interview_events) PRIMARY KEY,
 interview_id bigint NOT NULL REFERENCES dbo.application_interviews(id),action nvarchar(50) NOT NULL,reason nvarchar(2000) NOT NULL,
 created_at datetimeoffset NOT NULL,created_by bigint NULL REFERENCES dbo.users(id)
);
IF COL_LENGTH('dbo.application_interviews','scorecard_template_id') IS NULL ALTER TABLE dbo.application_interviews ADD scorecard_template_id bigint NULL REFERENCES dbo.interview_scorecard_templates(id);
IF COL_LENGTH('dbo.application_interviews','criteria_json') IS NULL ALTER TABLE dbo.application_interviews ADD criteria_json nvarchar(max) NULL;
IF COL_LENGTH('dbo.application_interviews','interview_mode') IS NULL ALTER TABLE dbo.application_interviews ADD interview_mode nvarchar(20) NULL;
IF COL_LENGTH('dbo.application_interviews','scheduling_notes') IS NULL ALTER TABLE dbo.application_interviews ADD scheduling_notes nvarchar(2000) NULL;
IF COL_LENGTH('dbo.application_interviews','evaluations_released_at') IS NULL ALTER TABLE dbo.application_interviews ADD evaluations_released_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviews','evaluations_released_by') IS NULL ALTER TABLE dbo.application_interviews ADD evaluations_released_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.application_interviews','on_hold_at') IS NULL ALTER TABLE dbo.application_interviews ADD on_hold_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviewers','waived_at') IS NULL ALTER TABLE dbo.application_interviewers ADD waived_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviewers','waived_by') IS NULL ALTER TABLE dbo.application_interviewers ADD waived_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.application_interviewers','waiver_reason') IS NULL ALTER TABLE dbo.application_interviewers ADD waiver_reason nvarchar(2000) NULL;
ALTER TABLE dbo.interview_feedback ALTER COLUMN overall_score int NULL;
ALTER TABLE dbo.interview_feedback ALTER COLUMN recommendation_id bigint NULL;
ALTER TABLE dbo.interview_feedback ALTER COLUMN submitted_at datetimeoffset NULL;
IF COL_LENGTH('dbo.interview_feedback','weighted_score') IS NULL ALTER TABLE dbo.interview_feedback ADD weighted_score decimal(5,3) NULL;
IF COL_LENGTH('dbo.interview_feedback','scores_json') IS NULL ALTER TABLE dbo.interview_feedback ADD scores_json nvarchar(max) NULL;
IF COL_LENGTH('dbo.interview_feedback','revision') IS NULL ALTER TABLE dbo.interview_feedback ADD revision int NOT NULL CONSTRAINT DF_interview_feedback_revision DEFAULT(0);
IF OBJECT_ID('dbo.CK_interview_weighted_score','C') IS NULL EXEC('ALTER TABLE dbo.interview_feedback WITH CHECK ADD CONSTRAINT CK_interview_weighted_score CHECK(weighted_score IS NULL OR weighted_score BETWEEN 1 AND 5)');
IF OBJECT_ID('dbo.CK_interview_scores_json','C') IS NULL EXEC('ALTER TABLE dbo.interview_feedback WITH CHECK ADD CONSTRAINT CK_interview_scores_json CHECK(scores_json IS NULL OR ISJSON(scores_json)=1)');
IF OBJECT_ID('dbo.CK_interview_criteria_json','C') IS NULL EXEC('ALTER TABLE dbo.application_interviews WITH CHECK ADD CONSTRAINT CK_interview_criteria_json CHECK(criteria_json IS NULL OR ISJSON(criteria_json)=1)');
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.interview_scorecard_templates') AND name='UX_interview_template_name') CREATE UNIQUE INDEX UX_interview_template_name ON dbo.interview_scorecard_templates(company_id,name) WHERE deleted_at IS NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_interviews') AND name='UX_interview_round') CREATE UNIQUE INDEX UX_interview_round ON dbo.application_interviews(application_id,round_no) WHERE deleted_at IS NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_interviewers') AND name='UX_interview_active_employee') CREATE UNIQUE INDEX UX_interview_active_employee ON dbo.application_interviewers(interview_id,interviewer_employee_id) WHERE deleted_at IS NULL AND interviewer_employee_id IS NOT NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.interview_feedback') AND name='UX_interview_feedback_employee') CREATE UNIQUE INDEX UX_interview_feedback_employee ON dbo.interview_feedback(interview_id,interviewer_employee_id) WHERE deleted_at IS NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.interview_events') AND name='IX_interview_events_round') CREATE INDEX IX_interview_events_round ON dbo.interview_events(interview_id,created_at);
DECLARE @seed TABLE(type_code varchar(100),code varchar(100),name nvarchar(200),sort_order int);
INSERT @seed VALUES ('INTERVIEW_RECOMMENDATION','STRONG_NO_HIRE','Strong No',5),('INTERVIEW_STATUS','NO_SHOW','No show',5);
INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
SELECT t.id,NULL,s.code,s.name,s.sort_order,1,1,SYSDATETIMEOFFSET() FROM @seed s JOIN dbo.reference_types t ON t.type_code=s.type_code
WHERE NOT EXISTS(SELECT 1 FROM dbo.reference_values v WHERE v.reference_type_id=t.id AND v.company_id IS NULL AND v.value_code=s.code);
COMMIT;
