-- 158_VerifyEmployeeSkillsAndCourseSkills.sql
IF NOT EXISTS (
    SELECT 1 FROM sys.columns 
    WHERE object_id = OBJECT_ID(N'[dbo].[courses]') AND name = N'skills'
)
    THROW 50000, 'Column [skills] on [courses] missing', 1;

IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = N'employee_skills')
    THROW 50000, 'Table [employee_skills] missing', 1;
GO
