/*
    HQ HRMS - Migration 198: LMS Performance Indexes
    - Adds targeted filtered and covering indexes to eliminate full-table/key-lookup scans
      on course_modules, course_enrollments, course_versions, and audit_logs.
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
    THROW 55520, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Course Modules by version and sort order
IF OBJECT_ID('dbo.course_modules', 'U') IS NOT NULL
    AND COL_LENGTH('dbo.course_modules', 'course_version_id') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_modules')
          AND name = 'IX_course_modules_version_sort'
    )
BEGIN
    CREATE NONCLUSTERED INDEX IX_course_modules_version_sort
        ON dbo.course_modules(course_version_id, sort_order)
        WHERE course_version_id IS NOT NULL AND deleted_at IS NULL;
END;

-- 2. Course Enrollments by course, company, and version (covering common report & count columns)
IF OBJECT_ID('dbo.course_enrollments', 'U') IS NOT NULL
    AND COL_LENGTH('dbo.course_enrollments', 'course_version_id') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_enrollments')
          AND name = 'IX_course_enrollments_course_company_version'
    )
BEGIN
    CREATE NONCLUSTERED INDEX IX_course_enrollments_course_company_version
        ON dbo.course_enrollments(course_id, company_id, course_version_id)
        INCLUDE (status, removed_by_hr, enrolled_at, due_date, employee_id)
        WHERE deleted_at IS NULL;
END;

-- 3. Course Enrollments by employee and company ordered by recency
IF OBJECT_ID('dbo.course_enrollments', 'U') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_enrollments')
          AND name = 'IX_course_enrollments_employee_company'
    )
BEGIN
    CREATE NONCLUSTERED INDEX IX_course_enrollments_employee_company
        ON dbo.course_enrollments(employee_id, company_id, enrolled_at DESC)
        WHERE deleted_at IS NULL;
END;

-- 4. Course Versions by course, status, and version order
IF OBJECT_ID('dbo.course_versions', 'U') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_versions')
          AND name = 'IX_course_versions_course_status'
    )
BEGIN
    CREATE NONCLUSTERED INDEX IX_course_versions_course_status
        ON dbo.course_versions(course_id, status, version_no DESC)
        WHERE deleted_at IS NULL;
END;

-- 5. Audit Logs by company, entity type, and recency (LMS audit KPI & page queries)
IF OBJECT_ID('dbo.audit_logs', 'U') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.audit_logs')
          AND name = 'IX_audit_logs_company_entity_created'
    )
BEGIN
    CREATE NONCLUSTERED INDEX IX_audit_logs_company_entity_created
        ON dbo.audit_logs(company_id, entity_type, created_at DESC);
END;

COMMIT TRANSACTION;
PRINT 'Migration 198 (LMS Performance Indexes) completed successfully.';
