/*
    HQ HRMS - Migration 200: LMS Draft Course Pre-Assignments
    - Creates dbo.seq_course_version_pre_assignments
    - Creates dbo.course_version_pre_assignments to stage learner assignments on Draft / PendingApproval
      course versions without creating live enrollments or notifying learners until publish.
    - Adds unique filtered index UQ_course_version_pre_assignments_version_emp and covering lookup index
      IX_course_version_pre_assignments_course_version_company.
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
    THROW 55530, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

IF NOT EXISTS (
    SELECT 1 FROM sys.sequences
    WHERE schema_id = SCHEMA_ID('dbo') AND name = N'seq_course_version_pre_assignments'
)
BEGIN
    EXEC(N'CREATE SEQUENCE [dbo].[seq_course_version_pre_assignments] AS BIGINT START WITH 1 INCREMENT BY 1;');
END;

IF OBJECT_ID('dbo.course_version_pre_assignments', 'U') IS NULL
BEGIN
    EXEC(N'
        CREATE TABLE [dbo].[course_version_pre_assignments] (
            [id] BIGINT NOT NULL CONSTRAINT [PK_course_version_pre_assignments] PRIMARY KEY DEFAULT (NEXT VALUE FOR [dbo].[seq_course_version_pre_assignments]),
            [company_id] BIGINT NOT NULL,
            [course_id] BIGINT NOT NULL,
            [course_version_id] BIGINT NOT NULL,
            [employee_id] BIGINT NOT NULL,
            [due_days_override] INT NULL,
            [explicit_due_date] DATE NULL,
            [assigned_by_user_id] BIGINT NULL,
            [created_at] DATETIMEOFFSET NOT NULL DEFAULT (SYSUTCDATETIME()),
            [updated_at] DATETIMEOFFSET NULL,
            [deleted_at] DATETIMEOFFSET NULL,
            CONSTRAINT [FK_course_version_pre_assignments_company] FOREIGN KEY ([company_id]) REFERENCES [dbo].[companies]([id]) ON DELETE NO ACTION,
            CONSTRAINT [FK_course_version_pre_assignments_course] FOREIGN KEY ([course_id]) REFERENCES [dbo].[courses]([id]) ON DELETE NO ACTION,
            CONSTRAINT [FK_course_version_pre_assignments_version] FOREIGN KEY ([course_version_id]) REFERENCES [dbo].[course_versions]([id]) ON DELETE NO ACTION,
            CONSTRAINT [FK_course_version_pre_assignments_employee] FOREIGN KEY ([employee_id]) REFERENCES [dbo].[employees]([id]) ON DELETE NO ACTION,
            CONSTRAINT [FK_course_version_pre_assignments_assigned_by] FOREIGN KEY ([assigned_by_user_id]) REFERENCES [dbo].[users]([id]) ON DELETE NO ACTION
        );
    ');
END;

IF OBJECT_ID('dbo.course_version_pre_assignments', 'U') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_version_pre_assignments')
          AND name = 'UQ_course_version_pre_assignments_version_emp'
    )
BEGIN
    EXEC(N'
        CREATE UNIQUE NONCLUSTERED INDEX [UQ_course_version_pre_assignments_version_emp]
            ON [dbo].[course_version_pre_assignments]([course_version_id], [employee_id])
            WHERE [deleted_at] IS NULL;
    ');
END;

IF OBJECT_ID('dbo.course_version_pre_assignments', 'U') IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.course_version_pre_assignments')
          AND name = 'IX_course_version_pre_assignments_course_version_company'
    )
BEGIN
    EXEC(N'
        CREATE NONCLUSTERED INDEX [IX_course_version_pre_assignments_course_version_company]
            ON [dbo].[course_version_pre_assignments]([course_id], [course_version_id], [company_id])
            WHERE [deleted_at] IS NULL;
    ');
END;

COMMIT TRANSACTION;
PRINT 'Migration 200 (LMS Draft Pre-Assignments) completed successfully.';
