/*
    HQ HRMS - Migration 202: LMS Per-Version Course Metadata Snapshot
    - Adds per-version metadata columns to dbo.course_versions:
      title, category, description, skills, duration_minutes, is_mandatory,
      training_type, thumbnail_url, certificate_validity_months.
    - Backfills existing course_versions rows (where title IS NULL) from their parent dbo.courses row
      so every version holds an isolated metadata snapshot while preserving history.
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
    THROW 55540, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

IF OBJECT_ID('dbo.course_versions', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.course_versions', 'title') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [title] NVARCHAR(200) NULL;');

    IF COL_LENGTH('dbo.course_versions', 'category') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [category] NVARCHAR(100) NULL;');

    IF COL_LENGTH('dbo.course_versions', 'description') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [description] NVARCHAR(MAX) NULL;');

    IF COL_LENGTH('dbo.course_versions', 'skills') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [skills] NVARCHAR(1000) NULL;');

    IF COL_LENGTH('dbo.course_versions', 'duration_minutes') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [duration_minutes] INT NULL;');

    IF COL_LENGTH('dbo.course_versions', 'is_mandatory') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [is_mandatory] BIT NULL;');

    IF COL_LENGTH('dbo.course_versions', 'training_type') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [training_type] NVARCHAR(30) NULL;');

    IF COL_LENGTH('dbo.course_versions', 'thumbnail_url') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [thumbnail_url] NVARCHAR(500) NULL;');

    IF COL_LENGTH('dbo.course_versions', 'certificate_validity_months') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [certificate_validity_months] INT NULL;');

    EXEC(N'
        UPDATE v
        SET
            v.[title] = c.[title],
            v.[category] = c.[category],
            v.[description] = c.[description],
            v.[skills] = c.[skills],
            v.[duration_minutes] = COALESCE(
                (SELECT NULLIF(SUM(CASE WHEN m.[duration_minutes] > 0 THEN m.[duration_minutes] ELSE 0 END), 0)
                 FROM [dbo].[course_modules] m
                 WHERE m.[course_version_id] = v.[id] AND m.[deleted_at] IS NULL),
                c.[duration_minutes]
            ),
            v.[is_mandatory] = c.[is_mandatory],
            v.[training_type] = c.[training_type],
            v.[thumbnail_url] = c.[thumbnail_url],
            v.[certificate_validity_months] = c.[certificate_validity_months]
        FROM [dbo].[course_versions] v
        INNER JOIN [dbo].[courses] c ON c.[id] = v.[course_id]
        WHERE v.[title] IS NULL;
    ');
END;

COMMIT TRANSACTION;
PRINT 'Migration 202 (LMS Per-Version Course Metadata Snapshot) completed successfully.';
