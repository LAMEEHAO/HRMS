/*
    HQ HRMS - Verification Script 154: Verify Shared Course Library & Versions
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

DECLARE @passed int = 0;
DECLARE @failed int = 0;

-- 1. Verify sequences
IF OBJECT_ID('dbo.seq_course_versions', 'SO') IS NOT NULL
   AND OBJECT_ID('dbo.seq_course_audience_companies', 'SO') IS NOT NULL
   AND OBJECT_ID('dbo.seq_course_audience_departments', 'SO') IS NOT NULL
BEGIN
    PRINT '[PASS] Sequences exist.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] One or more sequences missing.';
    SET @failed += 1;
END

-- 2. Verify courses columns
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'enrolment_mode')
   AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'audience_scope')
   AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'copied_from_course_id')
BEGIN
    PRINT '[PASS] dbo.courses columns (enrolment_mode, audience_scope, copied_from_course_id) exist.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] dbo.courses columns missing.';
    SET @failed += 1;
END

-- 3. Verify course_versions table
IF OBJECT_ID('dbo.course_versions', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_versions') AND name = 'IX_course_versions_course_version')
BEGIN
    PRINT '[PASS] dbo.course_versions table and index exist.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] dbo.course_versions table or index missing.';
    SET @failed += 1;
END

-- 4. Verify course_audience_companies table
IF OBJECT_ID('dbo.course_audience_companies', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_audience_companies') AND name = 'IX_course_audience_companies_course_company')
BEGIN
    PRINT '[PASS] dbo.course_audience_companies table and index exist.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] dbo.course_audience_companies table or index missing.';
    SET @failed += 1;
END

-- 5. Verify course_audience_departments table
IF OBJECT_ID('dbo.course_audience_departments', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_audience_departments') AND name = 'IX_course_audience_departments_course_dept')
BEGIN
    PRINT '[PASS] dbo.course_audience_departments table and index exist.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] dbo.course_audience_departments table or index missing.';
    SET @failed += 1;
END

-- 6. Verify course_version_id references on modules, quizzes, enrollments
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_modules' AND COLUMN_NAME = 'course_version_id')
   AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_quizzes' AND COLUMN_NAME = 'course_version_id')
   AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'course_version_id')
   AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'enrol_source')
   AND EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'assigned_by_user_id')
BEGIN
    PRINT '[PASS] Version and enrollment columns exist.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] Version or enrollment columns missing.';
    SET @failed += 1;
END

-- 7. Verify platform module SHARED_COURSE_LIBRARY
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'SHARED_COURSE_LIBRARY'
      AND route_slug = 'shared-course-library'
      AND workspace_scope = 'SYSTEM'
      AND is_active = 1
)
BEGIN
    PRINT '[PASS] SHARED_COURSE_LIBRARY module registered with SYSTEM scope.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] SHARED_COURSE_LIBRARY module missing or misconfigured.';
    SET @failed += 1;
END

-- 8. Verify SUPER_ADMIN platform permission (company_id IS NULL)
IF EXISTS (
    SELECT 1 FROM dbo.role_module_permissions rmp
    JOIN dbo.modules m ON rmp.module_id = m.id
    JOIN dbo.roles r ON rmp.role_id = r.id
    WHERE m.module_code = 'SHARED_COURSE_LIBRARY'
      AND r.role_code = 'SUPER_ADMIN'
      AND rmp.company_id IS NULL
      AND rmp.can_view = 1
      AND rmp.can_create = 1
      AND rmp.can_edit = 1
      AND rmp.can_delete = 1
      AND rmp.can_approve = 1
      AND rmp.can_export = 1
)
BEGIN
    PRINT '[PASS] SUPER_ADMIN platform permissions seeded.';
    SET @passed += 1;
END
ELSE
BEGIN
    PRINT '[FAIL] SUPER_ADMIN platform permissions missing.';
    SET @failed += 1;
END

PRINT '-----------------------------------------';
IF @failed = 0
    PRINT 'ALL CHECKS PASSED (' + CAST(@passed AS varchar) + '/8)';
ELSE
    THROW 55502, 'Verification failed!', 1;
