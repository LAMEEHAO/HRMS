/*
    HRMS - Migration 147: Learning (LMS) Enhancements & Integrity
    - Creates sequence and table dbo.course_enrollment_progress (enrollment_id, module_id, completed_at)
    - Migrates existing valid completed_items_csv values to dbo.course_enrollment_progress
    - Creates sequence and table dbo.quiz_attempts (enrollment_id, quiz_id, started_at, submitted_at, score, passed, answers_json)
    - Adds max_attempts and retake_cooldown_minutes to dbo.course_quizzes
    - Adds superseded_at to dbo.course_certificates and adjusts unique index for recertification cycle history
    - Ensures LEARNING_AUDIT_TRAIL permissions are synchronized with COURSES_TRAINING
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Sequences
IF OBJECT_ID('dbo.seq_course_enrollment_progress', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_enrollment_progress AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.seq_quiz_attempts', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_quiz_attempts AS bigint START WITH 1 INCREMENT BY 1');

-- 2. Table: dbo.course_enrollment_progress
IF OBJECT_ID('dbo.course_enrollment_progress', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_enrollment_progress (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_enrollment_progress) PRIMARY KEY,
        enrollment_id bigint NOT NULL REFERENCES dbo.course_enrollments(id) ON DELETE CASCADE,
        module_id bigint NOT NULL REFERENCES dbo.course_modules(id) ON DELETE CASCADE,
        completed_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET())
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_enrollment_progress_enr_mod
        ON dbo.course_enrollment_progress(enrollment_id, module_id);

    CREATE NONCLUSTERED INDEX IX_course_enrollment_progress_enrollment
        ON dbo.course_enrollment_progress(enrollment_id);
END;

-- 3. Data Migration: Populate dbo.course_enrollment_progress from valid completed_items_csv
IF EXISTS (SELECT 1 FROM dbo.course_enrollments WHERE NULLIF(LTRIM(RTRIM(completed_items_csv)), '') IS NOT NULL)
BEGIN
    INSERT INTO dbo.course_enrollment_progress (enrollment_id, module_id, completed_at, created_at)
    SELECT DISTINCT
        e.id AS enrollment_id,
        TRY_CAST(LTRIM(RTRIM(s.value)) AS bigint) AS module_id,
        COALESCE(e.completion_date, e.updated_at, e.created_at, SYSDATETIMEOFFSET()) AS completed_at,
        COALESCE(e.completion_date, e.updated_at, e.created_at, SYSDATETIMEOFFSET()) AS created_at
    FROM dbo.course_enrollments e
    CROSS APPLY STRING_SPLIT(e.completed_items_csv, ',') s
    INNER JOIN dbo.course_modules m
        ON m.id = TRY_CAST(LTRIM(RTRIM(s.value)) AS bigint)
       AND m.course_id = e.course_id
       AND m.deleted_at IS NULL
    WHERE NULLIF(LTRIM(RTRIM(s.value)), '') IS NOT NULL
      AND TRY_CAST(LTRIM(RTRIM(s.value)) AS bigint) IS NOT NULL
      AND NOT EXISTS (
          SELECT 1 FROM dbo.course_enrollment_progress p
          WHERE p.enrollment_id = e.id AND p.module_id = m.id
      );
END;

-- 4. Table: dbo.quiz_attempts
IF OBJECT_ID('dbo.quiz_attempts', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.quiz_attempts (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_quiz_attempts) PRIMARY KEY,
        enrollment_id bigint NOT NULL REFERENCES dbo.course_enrollments(id) ON DELETE CASCADE,
        quiz_id bigint NOT NULL REFERENCES dbo.course_quizzes(id),
        started_at datetimeoffset NOT NULL,
        submitted_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        score int NOT NULL,
        passed bit NOT NULL,
        answers_json nvarchar(max) NOT NULL DEFAULT('{}'),
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET())
    );

    CREATE NONCLUSTERED INDEX IX_quiz_attempts_enrollment_quiz
        ON dbo.quiz_attempts(enrollment_id, quiz_id, submitted_at DESC);
END;

-- 5. Columns on dbo.course_quizzes: max_attempts, retake_cooldown_minutes
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_quizzes' AND COLUMN_NAME = 'max_attempts')
BEGIN
    ALTER TABLE dbo.course_quizzes ADD max_attempts int NULL;
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_quizzes' AND COLUMN_NAME = 'retake_cooldown_minutes')
BEGIN
    ALTER TABLE dbo.course_quizzes ADD retake_cooldown_minutes int NULL;
END;

-- 6. Column on dbo.course_certificates: superseded_at & Filtered Unique Index
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_certificates' AND COLUMN_NAME = 'superseded_at')
BEGIN
    ALTER TABLE dbo.course_certificates ADD superseded_at datetimeoffset NULL;
END;

IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_course_certificates_enrollment' AND object_id = OBJECT_ID('dbo.course_certificates'))
BEGIN
    DROP INDEX UQ_course_certificates_enrollment ON dbo.course_certificates;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_course_certificates_enrollment_active' AND object_id = OBJECT_ID('dbo.course_certificates'))
BEGIN
    EXEC('CREATE UNIQUE NONCLUSTERED INDEX UQ_course_certificates_enrollment_active
        ON dbo.course_certificates(enrollment_id)
        WHERE deleted_at IS NULL AND superseded_at IS NULL;');
END;

-- 7. Ensure LEARNING_AUDIT_TRAIL permissions are synchronized with COURSES_TRAINING
DECLARE @auditTrailModId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'LEARNING_AUDIT_TRAIL');
DECLARE @coursesTrainingModId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'COURSES_TRAINING');

IF @auditTrailModId IS NOT NULL AND @coursesTrainingModId IS NOT NULL
    AND ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'PersonalLearningSchemaOnly')), 0) = 0
BEGIN
    INSERT INTO dbo.role_module_permissions(
        role_id, module_id, company_id, can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT DISTINCT
        p.role_id,
        @auditTrailModId,
        p.company_id,
        1, 0, 0, 0, 0, 1, 1
    FROM dbo.role_module_permissions p
    WHERE p.module_id = @coursesTrainingModId AND p.can_view = 1
      AND NOT EXISTS (
          SELECT 1 FROM dbo.role_module_permissions x
          WHERE x.role_id = p.role_id
            AND x.module_id = @auditTrailModId
            AND ISNULL(x.company_id, -1) = ISNULL(p.company_id, -1)
      );
END;

COMMIT TRANSACTION;
