/*
    HQ HRMS - Migration 155: Course Quiz Per Version & Migration 153 Backfill Fix
    - Drops legacy UQ_course_quizzes_course (unique on course_id)
    - Adds filtered unique index on course_quizzes(course_version_id) where course_version_id IS NOT NULL AND deleted_at IS NULL
    - Adds filtered unique index on course_quizzes(course_id) where course_version_id IS NULL AND deleted_at IS NULL (legacy)
    - Enforces course_versions status to Draft, PendingApproval, Published, Retired (maps Archived to Retired)
    - Ensures Learning.RequireSeparateApprover setting matches system_settings table schema
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Replace unique index on dbo.course_quizzes
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_quizzes') AND name = 'UQ_course_quizzes_course')
BEGIN
    DROP INDEX UQ_course_quizzes_course ON dbo.course_quizzes;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_quizzes') AND name = 'UQ_course_quizzes_version')
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_quizzes_version
        ON dbo.course_quizzes(course_version_id)
        WHERE course_version_id IS NOT NULL AND deleted_at IS NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_quizzes') AND name = 'UQ_course_quizzes_course_legacy')
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_quizzes_course_legacy
        ON dbo.course_quizzes(course_id)
        WHERE course_version_id IS NULL AND deleted_at IS NULL;
END;

-- 2. Backfill fix for dbo.course_versions status
-- Map 'Archived' to 'Retired', and ensure only Draft, PendingApproval, Published, Retired
UPDATE dbo.course_versions
SET status = 'Retired',
    retired_at = ISNULL(retired_at, SYSDATETIMEOFFSET())
WHERE status = 'Archived';

UPDATE dbo.course_versions
SET status = 'Draft'
WHERE status NOT IN ('Draft', 'PendingApproval', 'Published', 'Retired');

-- 3. Confirm and fix system_settings insert for Learning.RequireSeparateApprover
IF OBJECT_ID('dbo.system_settings', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM dbo.system_settings
        WHERE setting_key = 'Learning.RequireSeparateApprover' AND company_id IS NULL AND deleted_at IS NULL
    )
    BEGIN
        DECLARE @new_setting_id bigint;
        IF OBJECT_ID('dbo.seq_system_settings', 'SO') IS NOT NULL
            SET @new_setting_id = NEXT VALUE FOR dbo.seq_system_settings;
        ELSE
            SET @new_setting_id = ISNULL((SELECT MAX(id) FROM dbo.system_settings), 0) + 1;

        INSERT INTO dbo.system_settings(
            id, company_id, setting_key, value_json, description,
            is_sensitive, is_active, is_override, created_at, updated_at,
            created_by, updated_by, deleted_at
        )
        VALUES (
            @new_setting_id, NULL, 'Learning.RequireSeparateApprover', '{"enabled":false}',
            'Requires a different platform administrator to approve and publish shared courses.',
            0, 1, 0, SYSDATETIMEOFFSET(), NULL,
            NULL, NULL, NULL
        );
    END;
END;

COMMIT TRANSACTION;
PRINT 'Migration 155 completed successfully.';
