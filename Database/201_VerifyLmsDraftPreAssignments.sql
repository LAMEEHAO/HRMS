/*
    HQ HRMS - Verify Migration 200: LMS Draft Course Pre-Assignments
*/
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55531, 'Expected HRMS or a disposable HRMS test database.', 1;

IF NOT EXISTS (
    SELECT 1 FROM sys.sequences
    WHERE schema_id = SCHEMA_ID('dbo') AND name = N'seq_course_version_pre_assignments'
)
    THROW 55532, 'Missing sequence dbo.seq_course_version_pre_assignments.', 1;

IF OBJECT_ID('dbo.course_version_pre_assignments', 'U') IS NULL
    THROW 55533, 'Missing table dbo.course_version_pre_assignments.', 1;

DECLARE @ColCount int = (
    SELECT COUNT(*)
    FROM sys.columns
    WHERE object_id = OBJECT_ID('dbo.course_version_pre_assignments')
      AND name IN (
        'id', 'company_id', 'course_id', 'course_version_id', 'employee_id',
        'due_days_override', 'explicit_due_date', 'assigned_by_user_id',
        'created_at', 'updated_at', 'deleted_at'
      )
);

IF @ColCount <> 11
    THROW 55534, 'Expected all 11 columns on dbo.course_version_pre_assignments.', 1;

DECLARE @PkCount int = (
    SELECT COUNT(*)
    FROM sys.key_constraints
    WHERE parent_object_id = OBJECT_ID('dbo.course_version_pre_assignments')
      AND type = 'PK'
);

IF @PkCount <> 1
    THROW 55535, 'Expected primary key on dbo.course_version_pre_assignments.', 1;

DECLARE @FkCount int = (
    SELECT COUNT(*)
    FROM sys.foreign_keys
    WHERE parent_object_id = OBJECT_ID('dbo.course_version_pre_assignments')
);

IF @FkCount < 5
    THROW 55536, 'Expected 5 foreign keys on dbo.course_version_pre_assignments.', 1;

DECLARE @IdxCount int = (
    SELECT COUNT(*)
    FROM sys.indexes
    WHERE object_id = OBJECT_ID('dbo.course_version_pre_assignments')
      AND name IN (
        'UQ_course_version_pre_assignments_version_emp',
        'IX_course_version_pre_assignments_course_version_company'
      )
      AND is_disabled = 0
);

IF @IdxCount <> 2
    THROW 55537, 'Expected both active indexes on dbo.course_version_pre_assignments.', 1;

SELECT
    t.name AS TableName,
    i.name AS IndexName,
    i.is_unique AS IsUnique,
    i.has_filter AS HasFilter
FROM sys.indexes i
INNER JOIN sys.tables t ON i.object_id = t.object_id
WHERE t.object_id = OBJECT_ID('dbo.course_version_pre_assignments')
  AND i.name IS NOT NULL
ORDER BY i.name;

PRINT 'Verification 201 passed: dbo.course_version_pre_assignments schema and indexes verified.';
