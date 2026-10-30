/*
    HQ HRMS - Migration 153: Platform-Managed Shared Course Library & Course Versions
    - Adds platform module SHARED_COURSE_LIBRARY (SYSTEM workspace scope, company_id NULL)
    - Adds enrolment_mode, audience_scope, copied_from_course_id to dbo.courses
    - Creates dbo.course_audience_companies and dbo.course_audience_departments
    - Creates dbo.course_versions for versioning, drafting, approval, and retirement
    - Adds course_version_id to dbo.course_modules, dbo.course_quizzes, and dbo.course_enrollments
    - Adds enrol_source and assigned_by_user_id to dbo.course_enrollments
    - Backfills version 1 for all existing courses and associates existing content/enrollments
    - Seeds SUPER_ADMIN platform permissions for SHARED_COURSE_LIBRARY
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Sequences
IF OBJECT_ID('dbo.seq_course_versions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_versions AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.seq_course_audience_companies', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_audience_companies AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.seq_course_audience_departments', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_course_audience_departments AS bigint START WITH 1 INCREMENT BY 1');

-- 2. Alter dbo.courses
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'enrolment_mode')
BEGIN
    ALTER TABLE dbo.courses ADD enrolment_mode varchar(30) NULL;
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'audience_scope')
BEGIN
    ALTER TABLE dbo.courses ADD audience_scope varchar(30) NOT NULL CONSTRAINT DF_courses_audience_scope DEFAULT('ALL');
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'courses' AND COLUMN_NAME = 'copied_from_course_id')
BEGIN
    ALTER TABLE dbo.courses ADD copied_from_course_id bigint NULL REFERENCES dbo.courses(id);
END;

-- 3. Create dbo.course_versions
IF OBJECT_ID('dbo.course_versions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_versions (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_versions) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id),
        version_no int NOT NULL,
        status varchar(30) NOT NULL DEFAULT('Draft'),
        change_note nvarchar(500) NULL,
        created_by bigint NULL REFERENCES dbo.users(id),
        created_at datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        submitted_by bigint NULL REFERENCES dbo.users(id),
        submitted_at datetimeoffset NULL,
        published_by bigint NULL REFERENCES dbo.users(id),
        published_at datetimeoffset NULL,
        retired_by bigint NULL REFERENCES dbo.users(id),
        retired_at datetimeoffset NULL,
        updated_at datetimeoffset NULL,
        deleted_at datetimeoffset NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_versions') AND name = 'IX_course_versions_course_version')
BEGIN
    CREATE UNIQUE INDEX IX_course_versions_course_version
        ON dbo.course_versions(course_id, version_no)
        WHERE deleted_at IS NULL;
END;

-- 4. Create dbo.course_audience_companies
IF OBJECT_ID('dbo.course_audience_companies', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_audience_companies (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_audience_companies) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id),
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        all_departments bit NOT NULL DEFAULT(1),
        created_at datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        deleted_at datetimeoffset NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_audience_companies') AND name = 'IX_course_audience_companies_course_company')
BEGIN
    CREATE UNIQUE INDEX IX_course_audience_companies_course_company
        ON dbo.course_audience_companies(course_id, company_id)
        WHERE deleted_at IS NULL;
END;

-- 5. Create dbo.course_audience_departments
IF OBJECT_ID('dbo.course_audience_departments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.course_audience_departments (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_course_audience_departments) PRIMARY KEY,
        course_id bigint NOT NULL REFERENCES dbo.courses(id),
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        department_id bigint NOT NULL REFERENCES dbo.departments(id),
        created_at datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET(),
        deleted_at datetimeoffset NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.course_audience_departments') AND name = 'IX_course_audience_departments_course_dept')
BEGIN
    CREATE UNIQUE INDEX IX_course_audience_departments_course_dept
        ON dbo.course_audience_departments(course_id, company_id, department_id)
        WHERE deleted_at IS NULL;
END;

-- 6. Add course_version_id to dbo.course_modules
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_modules' AND COLUMN_NAME = 'course_version_id')
BEGIN
    ALTER TABLE dbo.course_modules ADD course_version_id bigint NULL REFERENCES dbo.course_versions(id);
END;

-- 7. Add course_version_id to dbo.course_quizzes
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_quizzes' AND COLUMN_NAME = 'course_version_id')
BEGIN
    ALTER TABLE dbo.course_quizzes ADD course_version_id bigint NULL REFERENCES dbo.course_versions(id);
END;

-- 8. Alter dbo.course_enrollments
IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'enrol_source')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD enrol_source varchar(30) NULL CONSTRAINT DF_course_enrollments_enrol_source DEFAULT('SELF');
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'assigned_by_user_id')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD assigned_by_user_id bigint NULL REFERENCES dbo.users(id);
END;

IF NOT EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'course_enrollments' AND COLUMN_NAME = 'course_version_id')
BEGIN
    ALTER TABLE dbo.course_enrollments ADD course_version_id bigint NULL REFERENCES dbo.course_versions(id);
END;

-- 9. Backfill version 1 for all existing courses
INSERT INTO dbo.course_versions(
    course_id, version_no, status, change_note, created_by, created_at,
    published_by, published_at
)
SELECT
    c.id,
    1,
    ISNULL(c.status, 'Draft'),
    N'Initial version 1',
    c.created_by,
    c.created_at,
    CASE WHEN c.status = 'Published' THEN c.created_by ELSE NULL END,
    CASE WHEN c.status = 'Published' THEN c.created_at ELSE NULL END
FROM dbo.courses c
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.course_versions cv WHERE cv.course_id = c.id
);

-- Associate existing modules to version 1
EXEC(N'UPDATE cm
SET cm.course_version_id = cv.id
FROM dbo.course_modules cm
JOIN dbo.course_versions cv ON cv.course_id = cm.course_id AND cv.version_no = 1
WHERE cm.course_version_id IS NULL;');

-- Associate existing quizzes to version 1
EXEC(N'UPDATE cq
SET cq.course_version_id = cv.id
FROM dbo.course_quizzes cq
JOIN dbo.course_versions cv ON cv.course_id = cq.course_id AND cv.version_no = 1
WHERE cq.course_version_id IS NULL;');

-- Associate existing enrollments to version 1
EXEC(N'UPDATE ce
SET ce.course_version_id = cv.id
FROM dbo.course_enrollments ce
JOIN dbo.course_versions cv ON cv.course_id = ce.course_id AND cv.version_no = 1
WHERE ce.course_version_id IS NULL;');

-- Set default values for existing courses
EXEC(N'UPDATE dbo.courses
SET enrolment_mode = ''SELF''
WHERE company_id IS NULL AND enrolment_mode IS NULL;');

EXEC(N'UPDATE dbo.courses
SET audience_scope = ''ALL''
WHERE audience_scope IS NULL;');

EXEC(N'UPDATE dbo.course_enrollments
SET enrol_source = ''SELF''
WHERE enrol_source IS NULL;');

-- 10. Platform Module: SHARED_COURSE_LIBRARY
DECLARE @learningParentId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'LEARNING');
IF @learningParentId IS NULL
    THROW 55601, 'Parent module LEARNING not found.', 1;

DECLARE @sharedLibraryModuleId bigint;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'SHARED_COURSE_LIBRARY')
BEGIN
    SET @sharedLibraryModuleId = (SELECT ISNULL(MAX(id), 0) + 1 FROM dbo.modules);

    INSERT INTO dbo.modules(
        id, module_code, module_name, parent_module_id, description,
        sort_order, is_active, created_at, module_type, route_slug,
        icon_key, supports_create, supports_edit, supports_delete, supports_approve,
        supports_export, is_sensitive, is_system, workspace_scope, data_scope
    )
    VALUES (
        @sharedLibraryModuleId, 'SHARED_COURSE_LIBRARY', N'Shared Course Library', @learningParentId,
        N'Platform-managed shared course library for company-wide and multi-company training programs.',
        7, 1, SYSDATETIMEOFFSET(), 'PAGE', 'shared-course-library',
        'book', 1, 1, 1, 1, 1, 0, 0, 'SYSTEM', 'ORGANIZATION'
    );
END
ELSE
BEGIN
    SELECT @sharedLibraryModuleId = id FROM dbo.modules WHERE module_code = 'SHARED_COURSE_LIBRARY';
    UPDATE dbo.modules
    SET is_active = 1,
        sort_order = 7,
        module_name = N'Shared Course Library',
        route_slug = 'shared-course-library',
        parent_module_id = @learningParentId,
        workspace_scope = 'SYSTEM',
        data_scope = 'ORGANIZATION',
        supports_create = 1,
        supports_edit = 1,
        supports_delete = 1,
        supports_approve = 1,
        supports_export = 1
    WHERE id = @sharedLibraryModuleId;
END;

-- 11. Seed Platform Permissions for SUPER_ADMIN (company_id IS NULL)
DECLARE @superAdminRoleId bigint = (SELECT id FROM dbo.roles WHERE role_code = 'SUPER_ADMIN');
IF @superAdminRoleId IS NOT NULL
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM dbo.role_module_permissions
        WHERE role_id = @superAdminRoleId
          AND module_id = @sharedLibraryModuleId
          AND company_id IS NULL
    )
    BEGIN
        INSERT INTO dbo.role_module_permissions(
            role_id, module_id, company_id,
            can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
        )
        VALUES (
            @superAdminRoleId, @sharedLibraryModuleId, NULL,
            1, 1, 1, 1, 1, 1, 0
        );
    END
    ELSE
    BEGIN
        UPDATE dbo.role_module_permissions
        SET can_view = 1, can_create = 1, can_edit = 1, can_delete = 1, can_approve = 1, can_export = 1
        WHERE role_id = @superAdminRoleId
          AND module_id = @sharedLibraryModuleId
          AND company_id IS NULL;
    END;
END;

-- 12. Ensure System Setting for LMS Separate Approver exists
IF OBJECT_ID('dbo.system_settings', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.system_settings WHERE setting_key = 'Learning.RequireSeparateApprover' AND company_id IS NULL)
    BEGIN
        INSERT INTO dbo.system_settings(
            setting_key, company_id, value_json, description, is_sensitive, is_active, is_override, created_at
        )
        VALUES (
            'Learning.RequireSeparateApprover', NULL, '{"enabled":false}',
            'Requires a different platform administrator to approve and publish shared courses.',
            0, 1, 0, SYSDATETIMEOFFSET()
        );
    END;
END;

COMMIT TRANSACTION;
PRINT 'Migration 153 completed successfully.';
