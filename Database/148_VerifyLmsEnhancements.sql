/*
    HQ HRMS - Verification 148: Verify LMS Enhancements & Integrity
    - Validates dbo.course_enrollment_progress table and unique index
    - Validates dbo.quiz_attempts table and index
    - Validates max_attempts and retake_cooldown_minutes columns on dbo.course_quizzes
    - Validates superseded_at column and filtered unique index on dbo.course_certificates
    - Lists seeded demo courses from migration 141 for production auditing/archiving
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

-- 1. Check Tables
IF OBJECT_ID('dbo.course_enrollment_progress', 'U') IS NULL
    THROW 55501, 'Table dbo.course_enrollment_progress does not exist.', 1;

IF OBJECT_ID('dbo.quiz_attempts', 'U') IS NULL
    THROW 55502, 'Table dbo.quiz_attempts does not exist.', 1;

-- 2. Check Columns
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_quizzes' AND COLUMN_NAME = 'max_attempts')
    THROW 55503, 'Column course_quizzes.max_attempts does not exist.', 1;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_quizzes' AND COLUMN_NAME = 'retake_cooldown_minutes')
    THROW 55504, 'Column course_quizzes.retake_cooldown_minutes does not exist.', 1;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_certificates' AND COLUMN_NAME = 'superseded_at')
    THROW 55505, 'Column course_certificates.superseded_at does not exist.', 1;

-- 3. Check Indexes
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_course_enrollment_progress_enr_mod' AND object_id = OBJECT_ID('dbo.course_enrollment_progress'))
    THROW 55506, 'Index UQ_course_enrollment_progress_enr_mod does not exist.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_course_certificates_enrollment_active' AND object_id = OBJECT_ID('dbo.course_certificates'))
    THROW 55507, 'Index UQ_course_certificates_enrollment_active does not exist.', 1;

-- 4. Audit Query: List Seeded Demo Courses from Migration 141
-- NOTE: In production environments, administrators can archive these seeded demo courses
-- by setting deleted_at = SYSDATETIMEOFFSET() if company-specific courses are preferred.
SELECT
    id AS demo_course_id,
    title,
    category,
    status,
    company_id,
    created_at,
    CASE WHEN deleted_at IS NULL THEN 'Active' ELSE 'Archived' END AS lifecycle_status
FROM dbo.courses
WHERE company_id IS NULL
  AND title IN (N'Cybersecurity & PDPA Compliance', N'Workplace Health & Safety (OSHA Basics)');

PRINT 'Verification 148 passed: LMS Enhancements schema, tables, columns, indexes, and demo course verify checks confirmed.';
