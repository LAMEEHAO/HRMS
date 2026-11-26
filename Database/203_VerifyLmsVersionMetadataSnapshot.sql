/*
    HQ HRMS - Verify Migration 202: LMS Per-Version Course Metadata Snapshot
*/
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55541, 'Expected HRMS or a disposable HRMS test database.', 1;

IF OBJECT_ID('dbo.course_versions', 'U') IS NULL
    THROW 55542, 'Missing table dbo.course_versions.', 1;

DECLARE @ColCount int = (
    SELECT COUNT(*)
    FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.course_versions')
      AND name IN (
        'title', 'category', 'description', 'skills', 'duration_minutes',
        'is_mandatory', 'training_type', 'thumbnail_url', 'certificate_validity_months'
      )
);

IF @ColCount <> 9
    THROW 55543, 'Expected all 9 per-version metadata columns on dbo.course_versions.', 1;

DECLARE @UnbackfilledCount int = (
    SELECT COUNT(*)
    FROM dbo.course_versions v
    INNER JOIN dbo.courses c ON c.id = v.course_id
    WHERE v.deleted_at IS NULL
      AND c.deleted_at IS NULL
      AND v.title IS NULL
);

IF @UnbackfilledCount > 0
    THROW 55544, 'Found non-deleted course_versions rows with NULL title after Migration 202 backfill.', 1;

SELECT
    COUNT(*) AS ActiveVersions,
    SUM(CASE WHEN title IS NOT NULL THEN 1 ELSE 0 END) AS BackfilledVersions
FROM dbo.course_versions
WHERE deleted_at IS NULL;

PRINT 'Verification 203 passed: all 9 per-version metadata columns and backfill verified.';
