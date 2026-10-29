/*
    HQ HRMS - Migration 144: Course Publishing Target Audience (All / Dept / Individual)
    - Adds target_audience_type, auto_enroll, and due_days to dbo.courses
    - Adds due_date to dbo.course_enrollments
    - Creates dbo.course_target_departments and dbo.course_target_employees
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Alter dbo.courses
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'target_audience_type')
BEGIN
    ALTER TABLE dbo.courses ADD target_audience_type varchar(30) NOT NULL CONSTRAINT DF_courses_target_audience_type DEFAULT('ALL');
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'auto_enroll')
BEGIN
    ALTER TABLE dbo.courses ADD auto_enroll bit NOT NULL CONSTRAINT DF_courses_auto_enroll DEFAULT(0);
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'due_days')
BEGIN
    ALTER TABLE dbo.courses ADD due_days int NULL;
END;

-- 2. Alter dbo.course_enrollments
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'due_date')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD due_date datetimeoffset NULL;
END;

-- 3. Sequences
IF OBJECT_ID('dbo.seq_course_target_departments', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_target_departments AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.seq_course_target_employees', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_target_employees AS bigint START WITH 1 INCREMENT BY 1');

-- 4. Junction Table: dbo.course_target_departments
IF OBJECT_ID('dbo.course_target_departments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_target_departments (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_target_departments) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id) ON DELETE CASCADE,
        department_id bigint NOT NULL REFERENCES dbo.departments(id) ON DELETE CASCADE,
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        deleted_at datetimeoffset NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_target_departments_course_dept
        ON dbo.course_target_departments(course_id, department_id)
        WHERE deleted_at IS NULL;
END;

-- 5. Junction Table: dbo.course_target_employees
IF OBJECT_ID('dbo.course_target_employees', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_target_employees (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_target_employees) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id) ON DELETE CASCADE,
        employee_id bigint NOT NULL REFERENCES dbo.employees(id) ON DELETE CASCADE,
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        deleted_at datetimeoffset NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_course_target_employees_course_emp
        ON dbo.course_target_employees(course_id, employee_id)
        WHERE deleted_at IS NULL;
END;

COMMIT TRANSACTION;
