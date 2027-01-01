/*
    HRMS - Migration 149: LMS Recertification Cycles, Server-Side Quiz Timer & Audit Rights Correction
    - Adds cycle (int NOT NULL DEFAULT 1) to dbo.quiz_attempts
    - Makes submitted_at, score, passed, answers_json nullable on dbo.quiz_attempts to support server-tracked active attempts
    - Adds recert_cycle (int NOT NULL DEFAULT 1) and recert_started_at (datetimeoffset NULL) to dbo.course_enrollments
    - Corrects LEARNING_AUDIT_TRAIL permissions to grant only view (can_view = 1, can_export = 0, can_view_sensitive = 0)
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Columns on dbo.course_enrollments: recert_cycle, recert_started_at
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'recert_cycle')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD recert_cycle int NOT NULL CONSTRAINT DF_course_enrollments_recert_cycle DEFAULT 1;
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'recert_started_at')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD recert_started_at datetimeoffset NULL;
END;

-- 2. Columns on dbo.quiz_attempts: cycle, and nullable fields for active server-side attempts
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'quiz_attempts' AND COLUMN_NAME = 'cycle')
BEGIN
    ALTER TABLE dbo.quiz_attempts ADD cycle int NOT NULL CONSTRAINT DF_quiz_attempts_cycle DEFAULT 1;
END;

ALTER TABLE dbo.quiz_attempts ALTER COLUMN submitted_at datetimeoffset NULL;
ALTER TABLE dbo.quiz_attempts ALTER COLUMN score int NULL;
ALTER TABLE dbo.quiz_attempts ALTER COLUMN passed bit NULL;
ALTER TABLE dbo.quiz_attempts ALTER COLUMN answers_json nvarchar(max) NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_quiz_attempts_enrollment_quiz_cycle' AND object_id = OBJECT_ID('dbo.quiz_attempts'))
BEGIN
    EXEC(N'CREATE NONCLUSTERED INDEX IX_quiz_attempts_enrollment_quiz_cycle
        ON dbo.quiz_attempts(enrollment_id, quiz_id, cycle, submitted_at DESC);');
END;

-- 3. Review migration 147 section 7: correct LEARNING_AUDIT_TRAIL permissions
-- Grant only view (can_view = 1) to roles that manage courses, leaving export and sensitive-view to Access Right Setup (0)
DECLARE @auditTrailModId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'LEARNING_AUDIT_TRAIL');
IF @auditTrailModId IS NOT NULL
    AND ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'PersonalLearningSchemaOnly')), 0) = 0
BEGIN
    UPDATE dbo.role_module_permissions
    SET can_export = 0,
        can_view_sensitive = 0
    WHERE module_id = @auditTrailModId;
END;

COMMIT TRANSACTION;
