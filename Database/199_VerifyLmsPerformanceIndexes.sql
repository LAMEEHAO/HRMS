/*
    HQ HRMS - Verify Migration 198: LMS Performance Indexes
*/
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55521, 'Expected HRMS or a disposable HRMS test database.', 1;

SELECT
    t.name AS TableName,
    i.name AS IndexName,
    i.type_desc AS IndexType,
    i.is_disabled AS IsDisabled,
    i.has_filter AS HasFilter
FROM sys.indexes i
INNER JOIN sys.tables t ON i.object_id = t.object_id
WHERE i.name IN (
    'IX_course_modules_version_sort',
    'IX_course_enrollments_course_company_version',
    'IX_course_enrollments_employee_company',
    'IX_course_versions_course_status',
    'IX_audit_logs_company_entity_created'
)
ORDER BY t.name, i.name;

DECLARE @FoundCount int = (
    SELECT COUNT(*)
    FROM sys.indexes
    WHERE name IN (
        'IX_course_modules_version_sort',
        'IX_course_enrollments_course_company_version',
        'IX_course_enrollments_employee_company',
        'IX_course_versions_course_status',
        'IX_audit_logs_company_entity_created'
    )
);

IF @FoundCount <> 5
BEGIN
    THROW 55522, 'Expected all 5 LMS performance indexes to exist after Migration 198.', 1;
END;

PRINT 'Verification 199 passed: all 5 LMS performance indexes exist.';
