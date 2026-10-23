/* HQ HRMS - Module Setup (Phase 1 of IT Setup).
   Idempotent. Safe to run repeatedly and on both fresh and existing databases.
   1. Adds Module Setup columns to dbo.modules (guarded by COL_LENGTH).
   2. Adds CHECK constraints and a filtered unique index on route_slug.
   3. Seeds / updates the full module tree matched by module_code.
   Never deletes or renumbers existing rows; existing 8 module ids are preserved. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ---------------------------------------------------------------------------
   1. Columns
--------------------------------------------------------------------------- */
BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.modules', N'module_type') IS NULL
    ALTER TABLE dbo.modules ADD module_type varchar(10) NOT NULL CONSTRAINT DF_modules_module_type DEFAULT ('PAGE');

IF COL_LENGTH(N'dbo.modules', N'route_slug') IS NULL
    ALTER TABLE dbo.modules ADD route_slug varchar(150) NULL;

IF COL_LENGTH(N'dbo.modules', N'icon_key') IS NULL
    ALTER TABLE dbo.modules ADD icon_key varchar(50) NULL;

IF COL_LENGTH(N'dbo.modules', N'supports_create') IS NULL
    ALTER TABLE dbo.modules ADD supports_create bit NOT NULL CONSTRAINT DF_modules_supports_create DEFAULT (0);

IF COL_LENGTH(N'dbo.modules', N'supports_edit') IS NULL
    ALTER TABLE dbo.modules ADD supports_edit bit NOT NULL CONSTRAINT DF_modules_supports_edit DEFAULT (0);

IF COL_LENGTH(N'dbo.modules', N'supports_delete') IS NULL
    ALTER TABLE dbo.modules ADD supports_delete bit NOT NULL CONSTRAINT DF_modules_supports_delete DEFAULT (0);

IF COL_LENGTH(N'dbo.modules', N'supports_approve') IS NULL
    ALTER TABLE dbo.modules ADD supports_approve bit NOT NULL CONSTRAINT DF_modules_supports_approve DEFAULT (0);

IF COL_LENGTH(N'dbo.modules', N'supports_export') IS NULL
    ALTER TABLE dbo.modules ADD supports_export bit NOT NULL CONSTRAINT DF_modules_supports_export DEFAULT (0);

IF COL_LENGTH(N'dbo.modules', N'is_sensitive') IS NULL
    ALTER TABLE dbo.modules ADD is_sensitive bit NOT NULL CONSTRAINT DF_modules_is_sensitive DEFAULT (0);

IF COL_LENGTH(N'dbo.modules', N'is_system') IS NULL
    ALTER TABLE dbo.modules ADD is_system bit NOT NULL CONSTRAINT DF_modules_is_system DEFAULT (0);

COMMIT TRANSACTION;
GO

/* ---------------------------------------------------------------------------
   2. Constraints and indexes
--------------------------------------------------------------------------- */
/* module_type must be GROUP or PAGE. */
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_modules_module_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[modules]'))
    ALTER TABLE dbo.modules WITH CHECK ADD CONSTRAINT CK_modules_module_type
        CHECK (module_type IN ('GROUP', 'PAGE'));
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_modules_module_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[modules]'))
    ALTER TABLE dbo.modules CHECK CONSTRAINT CK_modules_module_type;
GO

/* Note: the PAGE/GROUP slug rule (CK_modules_slug_by_type) is added AFTER the
   seed below, because the existing baseline rows start as PAGE with a NULL slug
   and would violate the rule until the seed corrects their type/slug. */

/* Unique route_slug among non-null values (filtered unique index). */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'[dbo].[modules]') AND name = N'UX_modules_route_slug')
    CREATE UNIQUE NONCLUSTERED INDEX UX_modules_route_slug ON dbo.modules(route_slug)
        WHERE route_slug IS NOT NULL;
GO

/* ---------------------------------------------------------------------------
   3. Seed / update the module tree (idempotent, matched by module_code).
      A temp table holds the desired state; a MERGE-style upsert applies it
      without deleting or renumbering existing rows.
--------------------------------------------------------------------------- */
BEGIN TRANSACTION;

DECLARE @seed TABLE
(
    module_code       varchar(100)  NOT NULL PRIMARY KEY,
    module_name       nvarchar(200) NOT NULL,
    parent_code       varchar(100)  NULL,
    module_type       varchar(10)   NOT NULL,
    route_slug        varchar(150)  NULL,
    icon_key          varchar(50)   NULL,
    description       nvarchar(500) NULL,
    sort_order        int           NOT NULL,
    supports_create   bit           NOT NULL DEFAULT (0),
    supports_edit     bit           NOT NULL DEFAULT (0),
    supports_delete   bit           NOT NULL DEFAULT (0),
    supports_approve  bit           NOT NULL DEFAULT (0),
    supports_export   bit           NOT NULL DEFAULT (0),
    is_sensitive      bit           NOT NULL DEFAULT (0)
);

/* Columns: code, name, parent, type, slug, icon, desc, sort, C, E, D, A, X, sensitive
   Every seeded row is is_system = 1 (set on insert/update below).
   View is always supported; there is no supports_view column. */

/* -- Existing top-level rows: update type/is_system in place, keep ids/codes. -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('DASHBOARD',   N'Dashboard',            NULL, 'PAGE',  'dashboard', NULL,        NULL, 1,  0,0,0,0,0, 0),
 ('EMPLOYEE',    N'Employee Management',  NULL, 'GROUP', NULL,        'people',    NULL, 3,  0,0,0,0,0, 0),
 ('RECRUITMENT', N'Recruitment',          NULL, 'GROUP', NULL,        'briefcase', NULL, 4,  0,0,0,0,0, 0),
 ('ONBOARDING',  N'Onboarding',           NULL, 'GROUP', NULL,        NULL,        NULL, 20, 0,0,0,0,0, 0),
 ('APPRAISAL',   N'KPI & Appraisal',      NULL, 'GROUP', NULL,        'target',    NULL, 6,  0,0,0,0,0, 0),
 ('REPORTING',   N'Reporting',            NULL, 'GROUP', NULL,        NULL,        NULL, 21, 0,0,0,0,0, 0),
 ('SYSTEM',      N'System Setup',         NULL, 'GROUP', NULL,        'settings',  NULL, 2,  0,0,0,0,0, 0),
 ('ACCESS',      N'Access',               NULL, 'GROUP', NULL,        NULL,        NULL, 22, 0,0,0,0,0, 0);

/* -- New top-level groups -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('LEAVE',    N'e-Leave',        NULL, 'GROUP', NULL, 'calendar', NULL, 7, 0,0,0,0,0, 0),
 ('PAYROLL',  N'Payroll',        NULL, 'GROUP', NULL, 'wallet',   NULL, 8, 0,0,0,0,0, 0),
 ('LEARNING', N'Learning (LMS)', NULL, 'GROUP', NULL, 'learning', NULL, 9, 0,0,0,0,0, 0);

/* -- System Setup > IT Setup (group) and its pages -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('IT_SETUP',                N'IT Setup',                'SYSTEM',   'GROUP', NULL, NULL, N'IT Setup functions that make the sidebar and access matrix database-driven.', 1, 0,0,0,0,0, 0),
 ('MODULE_SETUP',            N'Module Setup',            'IT_SETUP', 'PAGE', 'module-setup',            NULL, N'Define and maintain the module (menu) tree.', 1, 1,1,0,0,1, 0),
 ('USER_GROUP_SETUP',        N'User Group Setup',        'IT_SETUP', 'PAGE', 'user-group-setup',        NULL, NULL, 2, 1,1,1,0,1, 0),
 ('ACCESS_RIGHT_SETUP',      N'Access Right Setup',      'IT_SETUP', 'PAGE', 'access-right-setup',      NULL, NULL, 3, 0,1,0,0,1, 0),
 ('USER_ACCESS_GROUP_SETUP', N'User Access Group Setup', 'IT_SETUP', 'PAGE', 'user-access-group-setup', NULL, NULL, 4, 1,1,1,0,1, 0),
 ('SYSTEM_PARAMETER_SETUP',  N'System Parameter Setup',  'IT_SETUP', 'PAGE', 'system-parameter-setup',  NULL, NULL, 5, 1,1,1,0,1, 0);

/* -- System Setup > HR Setup (group) and its pages -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('HR_SETUP',           N'HR Setup',           'SYSTEM',   'GROUP', NULL, NULL, N'Company structure and HR reference data.', 2, 0,0,0,0,0, 0),
 ('COMPANY',            N'Company',            'HR_SETUP', 'PAGE', 'company',           NULL, NULL, 1, 1,1,1,0,1, 0),
 ('BRANCH_SITE',        N'Branch / Site',      'HR_SETUP', 'PAGE', 'branch-site',       NULL, NULL, 2, 1,1,1,0,1, 0),
 ('DEPARTMENT',         N'Department',         'HR_SETUP', 'PAGE', 'department',        NULL, NULL, 3, 1,1,1,0,1, 0),
 ('POSITION',           N'Position',           'HR_SETUP', 'PAGE', 'position',          NULL, NULL, 4, 1,1,1,0,1, 0),
 ('JOB_GRADE',          N'Job Grade',          'HR_SETUP', 'PAGE', 'job-grade',         NULL, NULL, 5, 1,1,1,0,1, 0),
 ('HR_REFERENCE_DATA',  N'HR Reference Data',  'HR_SETUP', 'PAGE', 'hr-reference-data', NULL, NULL, 6, 1,1,1,0,1, 0);

/* -- Employee Management -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('EMP_DIRECTORY',            N'Employee Directory',    'EMPLOYEE',            'GROUP', NULL, NULL, NULL, 1, 0,0,0,0,0, 0),
 ('EMPLOYEE_LIST',            N'Employee List',         'EMP_DIRECTORY',       'PAGE', 'employee-list',        NULL, NULL, 1, 1,1,0,0,1, 1),

 ('EMP_PROFILE',              N'Employee Profile',      'EMPLOYEE',            'GROUP', NULL, NULL, NULL, 2, 0,0,0,0,0, 0),
 ('EMPLOYMENT_INFORMATION',   N'Employment Information','EMP_PROFILE',         'PAGE', 'employment-information', NULL, NULL, 1, 0,1,0,0,1, 0),
 ('PERSONAL_INFORMATION',     N'Personal Information',  'EMP_PROFILE',         'PAGE', 'personal-information',   NULL, NULL, 2, 0,1,0,0,1, 1),
 ('CONTACT_INFORMATION',      N'Contact Information',   'EMP_PROFILE',         'PAGE', 'contact-information',    NULL, NULL, 3, 0,1,0,0,1, 0),
 ('EMERGENCY_CONTACTS',       N'Emergency Contacts',    'EMP_PROFILE',         'PAGE', 'emergency-contacts',     NULL, NULL, 4, 1,1,1,0,1, 0),
 ('BANK_INFORMATION',         N'Bank Information',      'EMP_PROFILE',         'PAGE', 'bank-information',       NULL, NULL, 5, 0,1,0,0,1, 1),
 ('STATUTORY_INFORMATION',    N'Statutory Information', 'EMP_PROFILE',         'PAGE', 'statutory-information',  NULL, NULL, 6, 0,1,0,0,1, 1),
 ('DEPENDANTS',               N'Dependants',            'EMP_PROFILE',         'PAGE', 'dependants',             NULL, NULL, 7, 1,1,1,0,1, 0),
 ('DOCUMENTS',                N'Documents',             'EMP_PROFILE',         'PAGE', 'documents',              NULL, NULL, 8, 1,1,1,0,1, 1),

 ('EMPLOYMENT_MANAGEMENT',    N'Employment Management', 'EMPLOYEE',            'GROUP', NULL, NULL, NULL, 3, 0,0,0,0,0, 0),
 ('ASSIGNMENT_TRANSFER',      N'Assignment / Transfer', 'EMPLOYMENT_MANAGEMENT','PAGE', 'assignment-transfer',        NULL, NULL, 1, 1,1,0,1,1, 0),
 ('PROMOTION',                N'Promotion',             'EMPLOYMENT_MANAGEMENT','PAGE', 'promotion',                  NULL, NULL, 2, 1,1,0,1,1, 0),
 ('DEPT_POSITION_CHANGE',     N'Department / Position Change','EMPLOYMENT_MANAGEMENT','PAGE', 'department-position-change', NULL, NULL, 3, 1,1,0,1,1, 0),
 ('ASSIGNMENT_HISTORY',       N'Assignment History',    'EMPLOYMENT_MANAGEMENT','PAGE', 'assignment-history',         NULL, NULL, 4, 0,1,0,0,1, 0),

 ('EMPLOYEE_EXIT',            N'Employee Exit',         'EMPLOYEE',            'GROUP', NULL, NULL, NULL, 4, 0,0,0,0,0, 0),
 ('RESIGNATION_TERMINATION',  N'Resignation / Termination','EMPLOYEE_EXIT',    'PAGE', 'resignation-termination',    NULL, NULL, 1, 1,1,0,1,1, 0),
 ('EXIT_DETAILS',             N'Exit Details',          'EMPLOYEE_EXIT',       'PAGE', 'exit-details',               NULL, NULL, 2, 0,1,0,0,1, 0),
 ('CLEARANCE',                N'Clearance',             'EMPLOYEE_EXIT',       'PAGE', 'clearance',                  NULL, NULL, 3, 1,1,0,1,1, 0);

/* -- Recruitment -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('JOB_VACANCIES',        N'Job Vacancies',           'RECRUITMENT', 'PAGE', 'job-vacancies',        NULL, NULL, 1, 1,1,1,1,1, 0),
 ('CANDIDATES_APPLICANTS',N'Candidates / Applicants', 'RECRUITMENT', 'PAGE', 'candidates-applicants',NULL, NULL, 2, 1,1,0,0,1, 1),
 ('INTERVIEWS',           N'Interviews',              'RECRUITMENT', 'PAGE', 'interviews',           NULL, NULL, 3, 1,1,0,1,1, 0),
 ('JOB_OFFERS',           N'Job Offers',              'RECRUITMENT', 'PAGE', 'job-offers',           NULL, NULL, 4, 1,1,0,1,1, 1),
 ('RECRUITMENT_RECORDS',  N'Recruitment Records',     'RECRUITMENT', 'PAGE', 'recruitment-records',  NULL, NULL, 5, 0,1,0,0,1, 0);

/* -- KPI & Appraisal -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('CORPORATE_KPI',        N'Corporate KPI',        'APPRAISAL', 'PAGE', 'corporate-kpi',        NULL, NULL, 1, 1,1,0,1,1, 0),
 ('SITE_OPERATIONAL_KPI', N'Site Operational KPI', 'APPRAISAL', 'PAGE', 'site-operational-kpi', NULL, NULL, 2, 1,1,0,1,1, 0),
 ('STAFF_SCORECARD',      N'Staff Scorecard',      'APPRAISAL', 'PAGE', 'staff-scorecard',      NULL, NULL, 3, 0,1,0,1,1, 0),
 /* NCHAR(176) is the degree sign. Written this way so the script survives being
    piped through sqlcmd without an explicit input encoding flag, which previously
    stored it as mojibake (U+00C2 U+00B0). */
 ('APPRAISAL_360',        N'360' + NCHAR(176) + N' Appraisal', 'APPRAISAL', 'PAGE', '360-appraisal', NULL, NULL, 4, 0,1,0,1,1, 0),
 ('APPRAISAL_CYCLES',     N'Appraisal Cycles',     'APPRAISAL', 'PAGE', 'appraisal-cycles',     NULL, NULL, 5, 1,1,1,0,1, 0);

/* -- e-Leave -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('LEAVE_APPLICATIONS',        N'Leave Applications',          'LEAVE', 'PAGE', 'leave-applications',        NULL, NULL, 1, 1,1,0,0,1, 0),
 ('LEAVE_APPROVAL',            N'Leave Approval',              'LEAVE', 'PAGE', 'leave-approval',            NULL, NULL, 2, 0,1,0,1,1, 0),
 ('LEAVE_ENTITLEMENT_BALANCE', N'Leave Entitlement / Balance', 'LEAVE', 'PAGE', 'leave-entitlement-balance', NULL, NULL, 3, 0,1,0,0,1, 0),
 ('LEAVE_TYPES',               N'Leave Types',                 'LEAVE', 'PAGE', 'leave-types',               NULL, NULL, 4, 1,1,1,0,1, 0),
 ('LEAVE_RECORDS',             N'Leave Records',               'LEAVE', 'PAGE', 'leave-records',             NULL, NULL, 5, 0,1,0,0,1, 0);

/* -- Payroll (all sensitive) -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('SALARY_INFORMATION',    N'Salary Information',     'PAYROLL', 'PAGE', 'salary-information',    NULL, NULL, 1, 1,1,0,0,1, 1),
 ('PAYROLL_PROCESSING',    N'Payroll Processing',     'PAYROLL', 'PAGE', 'payroll-processing',    NULL, NULL, 2, 1,1,0,1,1, 1),
 ('ALLOWANCES_DEDUCTIONS', N'Allowances / Deductions','PAYROLL', 'PAGE', 'allowances-deductions', NULL, NULL, 3, 1,1,1,0,1, 1),
 ('PAYSLIPS',              N'Payslips',               'PAYROLL', 'PAGE', 'payslips',              NULL, NULL, 4, 0,1,0,0,1, 1),
 ('PAYROLL_RECORDS',       N'Payroll Records',        'PAYROLL', 'PAGE', 'payroll-records',       NULL, NULL, 5, 0,1,0,0,1, 1);

/* -- Learning (LMS) -- */
INSERT INTO @seed (module_code, module_name, parent_code, module_type, route_slug, icon_key, description, sort_order,
                   supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive) VALUES
 ('COURSES_TRAINING',   N'Courses / Training',   'LEARNING', 'PAGE', 'courses-training',   NULL, NULL, 1, 1,1,1,0,1, 0),
 ('TRAINING_ASSIGNMENT', N'Training Assignment', 'LEARNING', 'PAGE', 'training-assignment', NULL, NULL, 2, 1,1,0,0,1, 0),
 ('ENROLLMENT',         N'Enrollment',           'LEARNING', 'PAGE', 'enrollment',          NULL, NULL, 3, 1,1,0,1,1, 0),
 ('TRAINING_PROGRESS',  N'Training Progress',    'LEARNING', 'PAGE', 'training-progress',   NULL, NULL, 4, 0,1,0,0,1, 0),
 ('TRAINING_RECORDS',   N'Training Records',     'LEARNING', 'PAGE', 'training-records',    NULL, NULL, 5, 0,1,0,0,1, 0);

/* -- Upsert top-level rows first so their ids exist for children to reference. -- */
;WITH ordered AS
(
    SELECT *, CASE WHEN parent_code IS NULL THEN 0 ELSE 1 END AS depth_rank
    FROM @seed
)
/* Update existing rows (matched by module_code); keep id, created_at, created_by. */
UPDATE m
SET m.module_name      = s.module_name,
    m.module_type      = s.module_type,
    m.route_slug       = s.route_slug,
    m.icon_key         = s.icon_key,
    m.description      = COALESCE(s.description, m.description),
    m.sort_order       = s.sort_order,
    m.supports_create  = s.supports_create,
    m.supports_edit    = s.supports_edit,
    m.supports_delete  = s.supports_delete,
    m.supports_approve = s.supports_approve,
    m.supports_export  = s.supports_export,
    m.is_sensitive     = s.is_sensitive,
    m.is_system        = 1,
    m.is_active        = 1,
    m.deleted_at       = NULL,
    m.updated_at       = sysdatetimeoffset()
FROM dbo.modules m
JOIN @seed s ON s.module_code = m.module_code;

/* Insert new top-level rows (no parent). */
INSERT INTO dbo.modules
    (module_code, module_name, parent_module_id, description, sort_order, is_active,
     created_at, module_type, route_slug, icon_key,
     supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive, is_system)
SELECT s.module_code, s.module_name, NULL, s.description, s.sort_order, 1,
       sysdatetimeoffset(), s.module_type, s.route_slug, s.icon_key,
       s.supports_create, s.supports_edit, s.supports_delete, s.supports_approve, s.supports_export, s.is_sensitive, 1
FROM @seed s
WHERE s.parent_code IS NULL
  AND NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = s.module_code);

/* Iteratively insert child rows level by level so parent ids resolve
   (max depth is 4, so a few passes cover the whole tree). */
DECLARE @inserted int = 1;
WHILE @inserted > 0
BEGIN
    INSERT INTO dbo.modules
        (module_code, module_name, parent_module_id, description, sort_order, is_active,
         created_at, module_type, route_slug, icon_key,
         supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive, is_system)
    SELECT s.module_code, s.module_name, p.id, s.description, s.sort_order, 1,
           sysdatetimeoffset(), s.module_type, s.route_slug, s.icon_key,
           s.supports_create, s.supports_edit, s.supports_delete, s.supports_approve, s.supports_export, s.is_sensitive, 1
    FROM @seed s
    JOIN dbo.modules p ON p.module_code = s.parent_code
    WHERE s.parent_code IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = s.module_code);

    SET @inserted = @@ROWCOUNT;
END;

/* Re-point parents for rows that already existed but whose parent changed
   (safe: only affects seeded codes, never touches unmanaged rows). */
UPDATE m
SET m.parent_module_id = p.id,
    m.updated_at = sysdatetimeoffset()
FROM dbo.modules m
JOIN @seed s ON s.module_code = m.module_code
JOIN dbo.modules p ON p.module_code = s.parent_code
WHERE s.parent_code IS NOT NULL
  AND (m.parent_module_id IS NULL OR m.parent_module_id <> p.id);

COMMIT TRANSACTION;
GO

/* ---------------------------------------------------------------------------
   4. PAGE/GROUP slug rule. Added AFTER the seed so existing rows already have
      the correct module_type / route_slug and pass validation.
--------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_modules_slug_by_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[modules]'))
    ALTER TABLE dbo.modules WITH CHECK ADD CONSTRAINT CK_modules_slug_by_type
        CHECK
        (
            deleted_at IS NOT NULL
            OR (module_type = 'PAGE' AND route_slug IS NOT NULL)
            OR (module_type = 'GROUP' AND route_slug IS NULL)
        );
GO
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE object_id = OBJECT_ID(N'[dbo].[CK_modules_slug_by_type]') AND parent_object_id = OBJECT_ID(N'[dbo].[modules]'))
    ALTER TABLE dbo.modules CHECK CONSTRAINT CK_modules_slug_by_type;
GO
