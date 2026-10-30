/*
    HQ HRMS - Migration 151: Course Enrollment Removal Marker
    - Adds removed_by_hr (bit NOT NULL DEFAULT 0) to dbo.course_enrollments
    - Adds removal_reason (nvarchar(255) NULL) to dbo.course_enrollments
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Columns on dbo.course_enrollments: removed_by_hr, removal_reason
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'removed_by_hr')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD removed_by_hr bit NOT NULL CONSTRAINT DF_course_enrollments_removed_by_hr DEFAULT 0;
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'removal_reason')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD removal_reason nvarchar(255) NULL;
END;

COMMIT TRANSACTION;
