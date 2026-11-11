/*
    HQ HRMS - Migration 150: Verification for LMS Recertification Cycles, Server-Side Quiz Timer & Audit Rights Correction
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

DECLARE @passed int = 1;

-- 1. Check columns on course_enrollments
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'recert_cycle')
BEGIN
    PRINT 'FAIL: course_enrollments.recert_cycle missing.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: course_enrollments.recert_cycle verified.';

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'recert_started_at')
BEGIN
    PRINT 'FAIL: course_enrollments.recert_started_at missing.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: course_enrollments.recert_started_at verified.';

-- 2. Check columns and nullability on quiz_attempts
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'quiz_attempts' AND COLUMN_NAME = 'cycle')
BEGIN
    PRINT 'FAIL: quiz_attempts.cycle missing.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: quiz_attempts.cycle verified.';

IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'quiz_attempts' AND COLUMN_NAME = 'submitted_at' AND IS_NULLABLE = 'NO')
BEGIN
    PRINT 'FAIL: quiz_attempts.submitted_at should be nullable.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: quiz_attempts.submitted_at nullability verified.';

-- 3. Check LEARNING_AUDIT_TRAIL permissions
DECLARE @auditTrailModId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'LEARNING_AUDIT_TRAIL');
IF EXISTS (SELECT 1 FROM dbo.role_module_permissions WHERE module_id = @auditTrailModId AND (can_export = 1 OR can_view_sensitive = 1))
BEGIN
    PRINT 'FAIL: LEARNING_AUDIT_TRAIL still has default export or sensitive view grants.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: LEARNING_AUDIT_TRAIL permission correction verified (view only).';

IF @passed = 1
    PRINT 'ALL VERIFICATIONS PASSED.';
ELSE
    THROW 55501, 'Verification failed.', 1;
