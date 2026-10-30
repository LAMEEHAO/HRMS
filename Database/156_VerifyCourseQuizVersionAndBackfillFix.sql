/*
    HQ HRMS - Verification 156: Course Quiz Per Version & Backfill Fix
    - Validates UQ_course_quizzes_course is dropped
    - Validates UQ_course_quizzes_version is unique and filtered
    - Validates UQ_course_quizzes_course_legacy is unique and filtered
    - Validates course_versions status values are valid (Draft, PendingApproval, Published, Retired)
    - Validates Learning.RequireSeparateApprover exists in system_settings
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

-- Check 1: Old unique index UQ_course_quizzes_course must not exist
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_quizzes') AND name = 'UQ_course_quizzes_course')
    THROW 55601, 'Index UQ_course_quizzes_course should have been replaced.', 1;

-- Check 2: Filtered index UQ_course_quizzes_version must exist
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes 
    WHERE object_id = OBJECT_ID('dbo.course_quizzes') 
      AND name = 'UQ_course_quizzes_version'
      AND is_unique = 1 
      AND has_filter = 1
)
    THROW 55602, 'Filtered unique index UQ_course_quizzes_version is missing or not filtered unique.', 1;

-- Check 3: Filtered index UQ_course_quizzes_course_legacy must exist
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes 
    WHERE object_id = OBJECT_ID('dbo.course_quizzes') 
      AND name = 'UQ_course_quizzes_course_legacy'
      AND is_unique = 1 
      AND has_filter = 1
)
    THROW 55603, 'Filtered unique index UQ_course_quizzes_course_legacy is missing or not filtered unique.', 1;

-- Check 4: No course_versions have invalid status
IF EXISTS (
    SELECT 1 FROM dbo.course_versions
    WHERE status NOT IN ('Draft', 'PendingApproval', 'Published', 'Retired')
)
    THROW 55604, 'dbo.course_versions contains invalid status values.', 1;

-- Check 5: System setting Learning.RequireSeparateApprover exists
IF OBJECT_ID('dbo.system_settings', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM dbo.system_settings
        WHERE setting_key = 'Learning.RequireSeparateApprover' AND company_id IS NULL AND deleted_at IS NULL
    )
        THROW 55605, 'system_setting Learning.RequireSeparateApprover is missing.', 1;
END;

PRINT 'ALL CHECKS PASSED (5/5): Migration 155 verified successfully.';
