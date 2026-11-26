/*
    HQ HRMS - Migration 204: LMS Draft Planned Audience Snapshot
    - Adds nullable [planned_audience_json] NVARCHAR(MAX) column to [dbo].[course_versions]
      so Platform Admins can pre-manage audience & enrolment rules for Shared Course Draft
      versions (v1 or v2+) without modifying the live published version until publish.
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
    IF COL_LENGTH('dbo.course_versions', 'planned_audience_json') IS NULL
        EXEC(N'ALTER TABLE [dbo].[course_versions] ADD [planned_audience_json] NVARCHAR(MAX) NULL;');
END;

COMMIT TRANSACTION;
PRINT 'Migration 204 (LMS Draft Planned Audience Snapshot) completed successfully.';
