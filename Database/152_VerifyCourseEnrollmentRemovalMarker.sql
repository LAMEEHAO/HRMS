/*
    HQ HRMS - Migration 152: Verification for Course Enrollment Removal Marker
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

DECLARE @passed int = 1;

-- 1. Check columns on course_enrollments
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'removed_by_hr')
BEGIN
    PRINT 'FAIL: course_enrollments.removed_by_hr missing.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: course_enrollments.removed_by_hr verified.';

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'removal_reason')
BEGIN
    PRINT 'FAIL: course_enrollments.removal_reason missing.';
    SET @passed = 0;
END
ELSE
    PRINT 'PASS: course_enrollments.removal_reason verified.';

IF @passed = 1
    PRINT 'ALL VERIFICATIONS PASSED.';
ELSE
    THROW 55501, 'Course enrollment removal marker verification failed.', 1;
