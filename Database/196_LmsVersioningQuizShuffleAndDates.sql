/*
    HQ HRMS - Migration 196: LMS Split Assignment, Quiz Shuffle/Draw, Course Versioning & Availability Dates
    - Adds available_from / available_until (DATE NULL) to dbo.course_versions
    - Adds questions_to_draw / shuffle_questions / shuffle_options to dbo.course_quizzes
    - Adds question_paper_json to dbo.quiz_attempts
    - Backfills default v1 course_versions and links any legacy unversioned modules/quizzes/enrollments
    - Replaces UQ_course_enrollments_employee_course with per-version unique filtered indexes so learners
      who completed v1 can hold a separate v2 enrollment row when reassigned.
    Safe to run repeatedly.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
SET ANSI_PADDING ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Add Start/End Availability Dates on dbo.course_versions
IF OBJECT_ID('dbo.course_versions', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.course_versions', 'available_from') IS NULL
    BEGIN
        ALTER TABLE dbo.course_versions ADD available_from date NULL;
    END;

    IF COL_LENGTH('dbo.course_versions', 'available_until') IS NULL
    BEGIN
        ALTER TABLE dbo.course_versions ADD available_until date NULL;
    END;
END;

-- 2. Add Quiz Subset Draw & Shuffle settings on dbo.course_quizzes
IF OBJECT_ID('dbo.course_quizzes', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.course_quizzes', 'questions_to_draw') IS NULL
    BEGIN
        ALTER TABLE dbo.course_quizzes ADD questions_to_draw int NULL;
    END;

    IF COL_LENGTH('dbo.course_quizzes', 'shuffle_questions') IS NULL
    BEGIN
        ALTER TABLE dbo.course_quizzes
            ADD shuffle_questions bit NOT NULL CONSTRAINT DF_course_quizzes_shuffle_questions DEFAULT (1);
    END;

    IF COL_LENGTH('dbo.course_quizzes', 'shuffle_options') IS NULL
    BEGIN
        ALTER TABLE dbo.course_quizzes
            ADD shuffle_options bit NOT NULL CONSTRAINT DF_course_quizzes_shuffle_options DEFAULT (1);
    END;
END;

-- 3. Add persisted per-attempt Question Paper JSON on dbo.quiz_attempts
IF OBJECT_ID('dbo.quiz_attempts', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.quiz_attempts', 'question_paper_json') IS NULL
    BEGIN
        ALTER TABLE dbo.quiz_attempts ADD question_paper_json nvarchar(max) NULL;
    END;
END;

-- 4. Ensure every existing non-deleted course has at least v1 in dbo.course_versions and link legacy rows
IF OBJECT_ID('dbo.courses', 'U') IS NOT NULL AND OBJECT_ID('dbo.course_versions', 'U') IS NOT NULL
BEGIN
    INSERT INTO dbo.course_versions(
        course_id, version_no, status, change_note, created_by, created_at,
        published_by, published_at
    )
    SELECT
        c.id,
        1,
        CASE WHEN c.status = 'Published' THEN 'Published' ELSE 'Draft' END,
        N'Initial version 1',
        c.created_by,
        c.created_at,
        CASE WHEN c.status = 'Published' THEN c.created_by ELSE NULL END,
        CASE WHEN c.status = 'Published' THEN c.created_at ELSE NULL END
    FROM dbo.courses c
    WHERE c.deleted_at IS NULL
      AND NOT EXISTS (
          SELECT 1 FROM dbo.course_versions cv WHERE cv.course_id = c.id AND cv.deleted_at IS NULL
      );

    EXEC(N'UPDATE cm
    SET cm.course_version_id = cv.id
    FROM dbo.course_modules cm
    JOIN dbo.course_versions cv ON cv.course_id = cm.course_id AND cv.version_no = 1 AND cv.deleted_at IS NULL
    WHERE cm.course_version_id IS NULL;');

    EXEC(N'UPDATE cq
    SET cq.course_version_id = cv.id
    FROM dbo.course_quizzes cq
    JOIN dbo.course_versions cv ON cv.course_id = cq.course_id AND cv.version_no = 1 AND cv.deleted_at IS NULL
    WHERE cq.course_version_id IS NULL;');

    EXEC(N';WITH TargetVersion AS (
        SELECT
            course_id,
            id,
            ROW_NUMBER() OVER (
                PARTITION BY course_id
                ORDER BY CASE WHEN status = ''Published'' THEN 0 ELSE 1 END, version_no DESC
            ) AS rn
        FROM dbo.course_versions
        WHERE deleted_at IS NULL
    )
    UPDATE ce
    SET ce.course_version_id = tv.id
    FROM dbo.course_enrollments ce
    JOIN TargetVersion tv ON tv.course_id = ce.course_id AND tv.rn = 1
    WHERE ce.course_version_id IS NULL;');
END;

-- 5. Replace legacy per-(employee, course) unique index with per-(employee, course, version) unique indexes
IF OBJECT_ID('dbo.course_enrollments', 'U') IS NOT NULL
BEGIN
    IF EXISTS (
        SELECT 1 FROM sys.key_constraints
        WHERE parent_object_id = OBJECT_ID('dbo.course_enrollments')
          AND name = 'UQ_course_enrollments_employee_course'
    )
    BEGIN
        ALTER TABLE dbo.course_enrollments DROP CONSTRAINT UQ_course_enrollments_employee_course;
    END;

    IF EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_enrollments')
          AND name = 'UQ_course_enrollments_employee_course'
    )
    BEGIN
        DROP INDEX UQ_course_enrollments_employee_course ON dbo.course_enrollments;
    END;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_enrollments')
          AND name = 'UQ_course_enrollments_employee_course_version'
    )
    BEGIN
        CREATE UNIQUE NONCLUSTERED INDEX UQ_course_enrollments_employee_course_version
            ON dbo.course_enrollments(employee_id, course_id, course_version_id)
            WHERE course_version_id IS NOT NULL AND deleted_at IS NULL;
    END;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_enrollments')
          AND name = 'UQ_course_enrollments_employee_course_legacy'
    )
    BEGIN
        CREATE UNIQUE NONCLUSTERED INDEX UQ_course_enrollments_employee_course_legacy
            ON dbo.course_enrollments(employee_id, course_id)
            WHERE course_version_id IS NULL AND deleted_at IS NULL;
    END;
END;

COMMIT TRANSACTION;
PRINT 'Migration 196 completed successfully.';
