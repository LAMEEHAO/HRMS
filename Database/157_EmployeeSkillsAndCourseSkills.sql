-- 157_EmployeeSkillsAndCourseSkills.sql
-- Adds skills to courses table and creates employee_skills table

IF NOT EXISTS (
    SELECT 1 FROM sys.columns 
    WHERE object_id = OBJECT_ID(N'[dbo].[courses]') AND name = N'skills'
)
BEGIN
    ALTER TABLE [dbo].[courses] ADD [skills] NVARCHAR(1000) NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'seq_employee_skills')
BEGIN
    CREATE SEQUENCE [dbo].[seq_employee_skills] AS BIGINT START WITH 1 INCREMENT BY 1;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'employee_skills')
BEGIN
    CREATE TABLE [dbo].[employee_skills] (
        [id] BIGINT NOT NULL CONSTRAINT [PK_employee_skills] PRIMARY KEY DEFAULT (NEXT VALUE FOR [dbo].[seq_employee_skills]),
        [company_id] BIGINT NOT NULL,
        [employee_id] BIGINT NOT NULL,
        [skill_name] NVARCHAR(100) NOT NULL,
        [course_id] BIGINT NOT NULL,
        [enrollment_id] BIGINT NULL,
        [earned_at] DATETIMEOFFSET NOT NULL DEFAULT (SYSUTCDATETIME()),
        [created_at] DATETIMEOFFSET NOT NULL DEFAULT (SYSUTCDATETIME()),
        [deleted_at] DATETIMEOFFSET NULL
    );

    CREATE INDEX [IX_employee_skills_employee_course_skill] 
    ON [dbo].[employee_skills] ([employee_id], [course_id], [skill_name]);
END
GO
