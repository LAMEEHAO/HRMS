-- Deploy with the interview self-scheduling release after testing on a disposable database.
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
IF OBJECT_ID('dbo.application_interviews','U') IS NULL
    THROW 51001, 'Apply the existing interview prerequisites first.', 1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.seq_interviewer_availabilities','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_interviewer_availabilities AS bigint START WITH 1');
IF OBJECT_ID('dbo.interviewer_availabilities','U') IS NULL
CREATE TABLE dbo.interviewer_availabilities(
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_interviewer_availabilities) PRIMARY KEY,
 company_id bigint NOT NULL REFERENCES dbo.companies(id),
 employee_id bigint NOT NULL REFERENCES dbo.employees(id),
 user_id bigint NULL REFERENCES dbo.users(id),
 [date] date NOT NULL,
 start_time time NOT NULL,
 end_time time NOT NULL,
 slot_duration_minutes int NOT NULL CONSTRAINT DF_interviewer_availabilities_slot_duration DEFAULT(30),
 is_recurring bit NOT NULL DEFAULT(0),
 day_of_week int NULL CHECK(day_of_week BETWEEN 1 AND 7),
 created_at datetimeoffset NOT NULL,
 created_by bigint NULL REFERENCES dbo.users(id),
 updated_at datetimeoffset NULL,
 updated_by bigint NULL REFERENCES dbo.users(id),
 deleted_at datetimeoffset NULL,
 row_version rowversion NOT NULL,
 CONSTRAINT CK_interviewer_availability_time CHECK(end_time > start_time),
 CONSTRAINT CK_interviewer_availability_duration CHECK(slot_duration_minutes IN (15, 30, 45, 60, 90, 120))
);
IF COL_LENGTH('dbo.interviewer_availabilities','slot_duration_minutes') IS NULL
BEGIN
    ALTER TABLE dbo.interviewer_availabilities
        ADD slot_duration_minutes int NOT NULL
        CONSTRAINT DF_interviewer_availabilities_slot_duration DEFAULT(30) WITH VALUES;
END;
IF NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID('dbo.interviewer_availabilities') AND name = 'CK_interviewer_availability_duration')
BEGIN
    EXEC(N'ALTER TABLE dbo.interviewer_availabilities ADD CONSTRAINT CK_interviewer_availability_duration CHECK(slot_duration_minutes IN (15, 30, 45, 60, 90, 120));');
END;
IF COL_LENGTH('dbo.application_interviews','interviewer_employee_id') IS NULL
    ALTER TABLE dbo.application_interviews ADD interviewer_employee_id bigint NULL REFERENCES dbo.employees(id);
IF COL_LENGTH('dbo.application_interviews','slot_booked_at') IS NULL
    ALTER TABLE dbo.application_interviews ADD slot_booked_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviews','candidate_ip_address') IS NULL
    ALTER TABLE dbo.application_interviews ADD candidate_ip_address nvarchar(64) NULL;
IF COL_LENGTH('dbo.application_interviews','cancelled_at') IS NULL
BEGIN
    ALTER TABLE dbo.application_interviews ADD cancelled_at datetimeoffset NULL;
    IF COL_LENGTH('dbo.application_interviews','status_id') IS NOT NULL
    BEGIN
        EXEC(N'UPDATE i SET i.cancelled_at = COALESCE(i.updated_at, i.created_at, SYSDATETIMEOFFSET())
               FROM dbo.application_interviews i
               JOIN dbo.reference_values r ON r.id = i.status_id
               WHERE r.value_code = ''CANCELLED'' AND i.cancelled_at IS NULL;');
    END;
END;
IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.application_interviews') AND name='UX_interview_round')
    DROP INDEX UX_interview_round ON dbo.application_interviews;
EXEC(N'CREATE UNIQUE INDEX UX_interview_round ON dbo.application_interviews(application_id,round_no) WHERE deleted_at IS NULL AND cancelled_at IS NULL;');
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.interviewer_availabilities') AND name='IX_interviewer_availabilities_employee_date')
    CREATE INDEX IX_interviewer_availabilities_employee_date ON dbo.interviewer_availabilities(company_id,employee_id,[date]) WHERE deleted_at IS NULL;

IF COL_LENGTH('dbo.application_interviewers', 'is_lead_interviewer') IS NOT NULL
   AND COL_LENGTH('dbo.application_interviews', 'interviewer_employee_id') IS NOT NULL
    EXEC(N'UPDATE i
SET i.interviewer_employee_id = p.interviewer_employee_id
FROM dbo.application_interviews i
JOIN dbo.application_interviewers p ON p.interview_id = i.id AND p.is_lead_interviewer = 1 AND p.deleted_at IS NULL
WHERE i.interviewer_employee_id IS NULL;');

DECLARE @seed TABLE(type_code varchar(100),code varchar(100),name nvarchar(200),sort_order int);
INSERT @seed VALUES
    ('INTERVIEW_STATUS','PENDING_SLOT_SELECTION','Pending slot selection',1),
    ('INTERVIEW_RECOMMENDATION','FURTHER_INTERVIEW','Further interview required',3);
INSERT dbo.reference_values(reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
SELECT t.id,NULL,s.code,s.name,s.sort_order,1,1,SYSDATETIMEOFFSET() FROM @seed s JOIN dbo.reference_types t ON t.type_code=s.type_code
WHERE NOT EXISTS(SELECT 1 FROM dbo.reference_values v WHERE v.reference_type_id=t.id AND v.company_id IS NULL AND v.value_code=s.code);
COMMIT;
