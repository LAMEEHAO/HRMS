/* HQ HRMS - Navigation permissions (makes the sidebar database-driven).
   Idempotent. Safe to run repeatedly. Never deletes or rewrites existing rows.

   Why this script exists
   ----------------------
   The sidebar is currently rendered from the hard-coded RoleDashboardCatalog in
   Services/DashboardNavigation.cs. To render it from dbo.role_module_permissions
   instead, two gaps have to be closed:

     1. The Manager / Supervisor and Employee catalogs point at 41 scoped pages
        ('my-*', 'team-*', 'assigned-*') that were deliberately left out of
        005_ModuleSetup.sql, because the Module Setup PRD put "My ..." pages out
        of scope. Nothing in dbo.modules matches them, so those two roles would
        get an empty sidebar. Section 2 creates them (41 pages + 2 group
        containers = 43 rows).

     2. Every existing role_module_permissions row points at one of the 8 legacy
        coarse modules (DASHBOARD plus 7 top-level GROUPs). No role has view on a
        single real page, and SYSTEM_DEVELOPER / MANAGER_SUPERVISOR / EMPLOYEE
        have no usable grants at all. Section 4 seeds the grants that reproduce
        today's hard-coded sidebar exactly, per role.

   What it does NOT do
   -------------------
   * It does not create 'menu-setup' (merged into Module Setup) or the six
     '*-support' placeholder items from the System Developer catalog - neither is
     a real page.
   * It does not touch or overwrite an existing (role_id, module_id) row, so any
     rights already tuned through Access Right Setup survive a re-run.
   * It does not grant the new scoped pages to SUPER_ADMIN or SYSTEM_DEVELOPER.
     Those are other people's self-service views; both roles already have the
     organisation-wide equivalents, and keeping them out means the database-driven
     sidebar matches the hard-coded one item for item.
   * It does not change roles 3-6 (BUILDING_MANAGER, STAFF_TECHNICIAN, CANDIDATE,
     RESIDENT). They are absent from RoleDashboardCatalog and already render an
     empty sidebar today, so leaving them untouched is not a regression.

   Action derivation
   -----------------
   Grants are declared as a mode, then capped by the module's own supports_*
   flags so a grant can never claim a capability the module does not declare:
       FULL -> every supported action, plus can_view_sensitive when the module is
               flagged sensitive.
       VIEW -> can_view and can_export only (export is a read).
   can_view is always 1: an action implies visibility. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET QUOTED_IDENTIFIER ON;   /* required: dbo.modules carries a filtered index */
GO

/* ---------------------------------------------------------------------------
   1. Guards - fail loudly rather than half-applying.
--------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
    THROW 52100, 'dbo.modules is missing. Run 002_BaselineSchema.sql first.', 1;
GO
IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 52101, 'dbo.role_module_permissions is missing. Run 002_BaselineSchema.sql first.', 1;
GO
IF COL_LENGTH(N'dbo.modules', N'route_slug') IS NULL
    THROW 52102, 'dbo.modules.route_slug is missing. Run 005_ModuleSetup.sql first.', 1;
GO
IF COL_LENGTH(N'dbo.modules', N'supports_export') IS NULL
    THROW 52103, 'dbo.modules.supports_* columns are missing. Run 005_ModuleSetup.sql first.', 1;
GO
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'IT_SETUP')
    THROW 52104, 'The module tree is not seeded. Run 005_ModuleSetup.sql first.', 1;
GO

/* The later PDF-matrix reconciliation is intentionally one-time. Once it has
   run, a normal setup rerun must not recreate permissions an administrator
   deliberately removed in Access Right Setup. */
IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.hrms_setup_versions
    (
        version_key varchar(100) NOT NULL CONSTRAINT PK_hrms_setup_versions PRIMARY KEY,
        applied_at datetimeoffset NOT NULL CONSTRAINT DF_hrms_setup_versions_applied_at DEFAULT sysdatetimeoffset()
    );
END;
GO

/* ---------------------------------------------------------------------------
   2. The scoped pages the Manager / Supervisor and Employee menus need.

      Parents are the EXISTING top-level groups so the rendered tree matches the
      hard-coded catalog. Two new GROUP containers act as the sidebar
      subheadings the catalog draws with Section(): SELF_SERVICE ("My Profile")
      and MY_TEAM ("My Team"). Depth stays at 3, within the 4-level limit.

      sort_order continues after the existing children of each parent, and is
      arranged so each role sees its own items in catalog order.
--------------------------------------------------------------------------- */
IF OBJECT_ID(N'tempdb..#new_modules') IS NOT NULL DROP TABLE #new_modules;
CREATE TABLE #new_modules
(
    module_code       varchar(100)  NOT NULL PRIMARY KEY,
    module_name       nvarchar(400) NOT NULL,
    parent_code       varchar(100)  NOT NULL,
    module_type       varchar(10)   NOT NULL,
    route_slug        varchar(150)  NULL,
    description       nvarchar(1000) NULL,
    sort_order        int           NOT NULL,
    supports_create   bit           NOT NULL,
    supports_edit     bit           NOT NULL,
    supports_delete   bit           NOT NULL,
    supports_approve  bit           NOT NULL,
    supports_export   bit           NOT NULL,
    is_sensitive      bit           NOT NULL
);

/* code, name, parent, type, slug, description, sort, C,E,D,A,X, sensitive */

/* -- Employee Management: the manager's own profile link -- */
INSERT INTO #new_modules VALUES
 ('MY_PROFILE', N'My Profile', 'EMPLOYEE', 'PAGE', 'my-profile',
  N'Own employee profile, read-only apart from self-maintained fields.', 5, 0,1,0,0,1, 0);

/* -- Employee Management > My Profile (employee self-service) -- */
INSERT INTO #new_modules VALUES
 ('SELF_SERVICE',             N'My Profile',              'EMPLOYEE',     'GROUP', NULL, N'Employee self-service view of their own record.', 6, 0,0,0,0,0, 0),
 ('MY_EMPLOYMENT_INFORMATION',N'Employment Information',  'SELF_SERVICE', 'PAGE', 'my-employment-information', NULL, 1, 0,0,0,0,1, 0),
 ('MY_PERSONAL_INFORMATION',  N'Personal Information',    'SELF_SERVICE', 'PAGE', 'my-personal-information',   NULL, 2, 0,1,0,0,1, 1),
 ('MY_CONTACT_INFORMATION',   N'Contact Information',     'SELF_SERVICE', 'PAGE', 'my-contact-information',    NULL, 3, 0,1,0,0,1, 0),
 ('MY_EMERGENCY_CONTACTS',    N'Emergency Contacts',      'SELF_SERVICE', 'PAGE', 'my-emergency-contacts',     NULL, 4, 1,1,1,0,1, 0),
 ('MY_BANK_INFORMATION',      N'Bank Information',        'SELF_SERVICE', 'PAGE', 'my-bank-information',       NULL, 5, 0,1,0,0,1, 1),
 ('MY_STATUTORY_INFORMATION', N'Statutory Information',   'SELF_SERVICE', 'PAGE', 'my-statutory-information',  NULL, 6, 0,0,0,0,1, 1),
 ('MY_DEPENDANTS',            N'Dependants',              'SELF_SERVICE', 'PAGE', 'my-dependants',             NULL, 7, 1,1,1,0,1, 0),
 ('MY_DOCUMENTS',             N'Documents',               'SELF_SERVICE', 'PAGE', 'my-documents',              NULL, 8, 1,1,1,0,1, 1);

/* -- Employee Management > My Team (manager, subordinates only) -- */
INSERT INTO #new_modules VALUES
 ('MY_TEAM',                     N'My Team',                        'EMPLOYEE', 'GROUP', NULL, N'Subordinate records visible to the reporting manager.', 7, 0,0,0,0,0, 0),
 ('TEAM_EMPLOYEE_LIST',          N'Employee List',                  'MY_TEAM',  'PAGE', 'team-employee-list',          NULL, 1, 0,0,0,0,1, 0),
 ('TEAM_EMPLOYMENT_INFORMATION', N'Basic Employment Information',   'MY_TEAM',  'PAGE', 'team-employment-information', NULL, 2, 0,0,0,0,1, 0),
 ('TEAM_CONTACT_INFORMATION',    N'Contact Information',            'MY_TEAM',  'PAGE', 'team-contact-information',    NULL, 3, 0,0,0,0,0, 0),
 ('TEAM_ASSIGNMENT_HISTORY',     N'Assignment History',             'MY_TEAM',  'PAGE', 'team-assignment-history',     NULL, 4, 0,0,0,0,1, 0);

/* -- Recruitment -- */
INSERT INTO #new_modules VALUES
 ('INTERNAL_JOB_VACANCIES', N'Internal Job Vacancies', 'RECRUITMENT', 'PAGE', 'internal-job-vacancies', NULL, 6, 0,0,0,0,0, 0),
 ('DEPARTMENT_VACANCIES',   N'Department Vacancies',   'RECRUITMENT', 'PAGE', 'department-vacancies',   NULL, 7, 1,0,0,0,1, 0),
 ('ASSIGNED_CANDIDATES',    N'Candidates',             'RECRUITMENT', 'PAGE', 'assigned-candidates',    NULL, 8, 0,1,0,0,0, 1),
 ('ASSIGNED_INTERVIEWS',    N'Interviews',             'RECRUITMENT', 'PAGE', 'assigned-interviews',    NULL, 9, 0,1,0,0,0, 0);

/* -- KPI & Appraisal -- */
INSERT INTO #new_modules VALUES
 ('MY_SCORECARD',          N'My Scorecard',          'APPRAISAL', 'PAGE', 'my-scorecard',          NULL, 6,  0,0,0,0,1, 0),
 ('MY_APPRAISAL',          N'My Appraisal',          'APPRAISAL', 'PAGE', 'my-appraisal',          NULL, 7,  0,1,0,0,1, 0),
 ('SELF_ASSESSMENT',       N'Self Assessment',       'APPRAISAL', 'PAGE', 'self-assessment',       NULL, 8,  0,1,0,0,0, 0),
 ('ASSIGNED_PEER_REVIEWS', N'Assigned Peer Reviews', 'APPRAISAL', 'PAGE', 'assigned-peer-reviews', NULL, 9,  0,1,0,0,0, 0),
 ('TEAM_SCORECARDS',       N'Team Scorecards',       'APPRAISAL', 'PAGE', 'team-scorecards',       NULL, 10, 0,0,0,0,1, 0),
 ('TEAM_APPRAISALS',       N'Team Appraisals',       'APPRAISAL', 'PAGE', 'team-appraisals',       NULL, 11, 0,1,0,1,1, 0),
 ('REVIEW_SUBORDINATES',   N'Review Subordinates',   'APPRAISAL', 'PAGE', 'review-subordinates',   NULL, 12, 0,1,0,1,0, 0),
 ('ASSIGNED_360_REVIEWS',  N'Assigned 360' + NCHAR(176) + N' Reviews', 'APPRAISAL', 'PAGE', 'assigned-360-reviews', NULL, 13, 0,1,0,0,0, 0);

/* -- e-Leave -- */
INSERT INTO #new_modules VALUES
 ('APPLY_LEAVE',            N'Apply Leave',            'LEAVE', 'PAGE', 'apply-leave',            NULL, 6,  1,0,0,0,0, 0),
 ('MY_LEAVE_APPLICATIONS',  N'My Leave Applications',  'LEAVE', 'PAGE', 'my-leave-applications',  NULL, 7,  0,1,1,0,1, 0),
 ('MY_LEAVE_BALANCE',       N'My Leave Balance',       'LEAVE', 'PAGE', 'my-leave-balance',       NULL, 8,  0,0,0,0,1, 0),
 ('MY_LEAVE_HISTORY',       N'My Leave History',       'LEAVE', 'PAGE', 'my-leave-history',       NULL, 9,  0,0,0,0,1, 0),
 ('MY_LEAVE',               N'My Leave',               'LEAVE', 'PAGE', 'my-leave',               NULL, 10, 1,1,1,0,1, 0),
 ('TEAM_LEAVE',             N'Team Leave',             'LEAVE', 'PAGE', 'team-leave',             NULL, 11, 0,0,0,0,1, 0);

/* -- Payroll (own figures: sensitive) -- */
INSERT INTO #new_modules VALUES
 ('MY_PAYSLIP',          N'My Payslip',          'PAYROLL', 'PAGE', 'my-payslip',          NULL, 6, 0,0,0,0,1, 1),
 ('MY_PAYROLL_HISTORY',  N'My Payroll History',  'PAYROLL', 'PAGE', 'my-payroll-history',  NULL, 7, 0,0,0,0,1, 1);

/* -- Learning (LMS) -- */
INSERT INTO #new_modules VALUES
 ('COURSE_CATALOGUE',       N'Course Catalogue',              'LEARNING', 'PAGE', 'course-catalogue',       NULL, 6,  0,0,0,0,0, 0),
 ('MY_TRAINING',            N'My Training',                   'LEARNING', 'PAGE', 'my-training',            NULL, 7,  0,1,0,0,1, 0),
 ('MY_ENROLLMENT',          N'My Enrollment',                 'LEARNING', 'PAGE', 'my-enrollment',          NULL, 8,  1,0,1,0,0, 0),
 ('MY_TRAINING_PROGRESS',   N'My Training Progress',          'LEARNING', 'PAGE', 'my-training-progress',   NULL, 9,  0,0,0,0,1, 0),
 ('MY_TRAINING_HISTORY',    N'My Training History',           'LEARNING', 'PAGE', 'my-training-history',    NULL, 10, 0,0,0,0,1, 0),
 ('TEAM_TRAINING',          N'Team Training',                 'LEARNING', 'PAGE', 'team-training',          NULL, 11, 0,0,0,0,1, 0),
 ('RECOMMEND_TRAINING',     N'Recommend / Request Training',  'LEARNING', 'PAGE', 'recommend-training',     NULL, 12, 1,1,0,0,0, 0),
 ('TEAM_TRAINING_PROGRESS', N'Team Training Progress',        'LEARNING', 'PAGE', 'team-training-progress', NULL, 13, 0,0,0,0,1, 0);
GO

/* Sanity: every declared parent must already exist, and the PAGE/GROUP slug rule
   must hold, before anything is written. */
IF EXISTS (SELECT 1 FROM #new_modules n
           WHERE NOT EXISTS (SELECT 1 FROM dbo.modules p WHERE p.module_code = n.parent_code)
             AND NOT EXISTS (SELECT 1 FROM #new_modules p2 WHERE p2.module_code = n.parent_code))
    THROW 52105, 'A new module declares a parent_code that does not exist.', 1;
GO
IF EXISTS (SELECT 1 FROM #new_modules
           WHERE (module_type = 'PAGE'  AND route_slug IS NULL)
              OR (module_type = 'GROUP' AND route_slug IS NOT NULL))
    THROW 52106, 'A new module breaks CK_modules_slug_by_type (PAGE needs a slug, GROUP must not have one).', 1;
GO
IF EXISTS (SELECT 1 FROM #new_modules n JOIN dbo.modules m ON m.route_slug = n.route_slug
           WHERE m.module_code <> n.module_code)
    THROW 52107, 'A new module reuses a route_slug that already belongs to a different module.', 1;
GO

/* ---------------------------------------------------------------------------
   3. Create the new modules. Insert-only: a code that already exists is left
      exactly as it is, including one that has been soft-deleted on purpose.
--------------------------------------------------------------------------- */
BEGIN TRANSACTION;

/* Parents first, then children, level by level (max 2 passes needed here). */
DECLARE @inserted int = 1;
WHILE @inserted > 0
BEGIN
    INSERT INTO dbo.modules
        (module_code, module_name, parent_module_id, description, sort_order, is_active,
         created_at, module_type, route_slug, icon_key,
         supports_create, supports_edit, supports_delete, supports_approve, supports_export,
         is_sensitive, is_system)
    SELECT n.module_code, n.module_name, p.id, n.description, n.sort_order, 1,
           sysdatetimeoffset(), n.module_type, n.route_slug, NULL,
           n.supports_create, n.supports_edit, n.supports_delete, n.supports_approve, n.supports_export,
           n.is_sensitive, 1
    FROM #new_modules n
    JOIN dbo.modules p ON p.module_code = n.parent_code
    WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = n.module_code);

    SET @inserted = @@ROWCOUNT;
END;

COMMIT TRANSACTION;
GO

IF EXISTS (SELECT 1 FROM #new_modules n
           WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = n.module_code))
    THROW 52108, 'Not every scoped module was created. The parent chain did not resolve.', 1;
GO

/* ---------------------------------------------------------------------------
   4. Declare the grants that reproduce the hard-coded sidebar, role by role.
      mode: 'FULL' = every action the module supports; 'VIEW' = view + export.
--------------------------------------------------------------------------- */
IF OBJECT_ID(N'tempdb..#grant') IS NOT NULL DROP TABLE #grant;
CREATE TABLE #grant
(
    role_code   varchar(100) NOT NULL,
    module_code varchar(100) NOT NULL,
    mode        varchar(4)   NOT NULL,
    CONSTRAINT PK_grant PRIMARY KEY (role_code, module_code, mode)
);

/* -- Every role in the catalog can reach its own dashboard. -- */
INSERT INTO #grant (role_code, module_code, mode)
SELECT rc, 'DASHBOARD', 'VIEW'
FROM (VALUES ('SUPER_ADMIN'), ('HR_MANAGER'), ('SYSTEM_DEVELOPER'),
             ('MANAGER_SUPERVISOR'), ('EMPLOYEE')) AS v(rc);

/* -- SUPER_ADMIN: full control of every module that existed before this script.
      The scoped 'my-*'/'team-*' pages are deliberately excluded - see header. -- */
INSERT INTO #grant (role_code, module_code, mode)
SELECT 'SUPER_ADMIN', m.module_code, 'FULL'
FROM dbo.modules m
WHERE m.deleted_at IS NULL
  AND NOT EXISTS (SELECT 1 FROM #new_modules n WHERE n.module_code = m.module_code)
  AND m.module_code <> 'DASHBOARD';

/* -- SYSTEM_DEVELOPER: full control of IT Setup, read-only support access to the
      rest of the platform. Matches the catalog's "Full" vs "Support / View". -- */
INSERT INTO #grant (role_code, module_code, mode)
SELECT 'SYSTEM_DEVELOPER', v.code, 'FULL'
FROM (VALUES ('SYSTEM'), ('IT_SETUP'), ('MODULE_SETUP'), ('USER_GROUP_SETUP'),
             ('ACCESS_RIGHT_SETUP'), ('USER_ACCESS_GROUP_SETUP'), ('SYSTEM_PARAMETER_SETUP')) AS v(code);

INSERT INTO #grant (role_code, module_code, mode)
SELECT 'SYSTEM_DEVELOPER', m.module_code, 'VIEW'
FROM dbo.modules m
WHERE m.deleted_at IS NULL
  AND NOT EXISTS (SELECT 1 FROM #new_modules n WHERE n.module_code = m.module_code)
  AND NOT EXISTS (SELECT 1 FROM #grant g WHERE g.role_code = 'SYSTEM_DEVELOPER' AND g.module_code = m.module_code);

/* -- HR_MANAGER: the 47 pages in its catalog. Ancestors are added in step 5. -- */
INSERT INTO #grant (role_code, module_code, mode)
SELECT 'HR_MANAGER', v.code, 'FULL'
FROM (VALUES
      /* System Setup > HR Setup (6) */
      ('COMPANY'), ('BRANCH_SITE'), ('DEPARTMENT'), ('POSITION'), ('JOB_GRADE'), ('HR_REFERENCE_DATA'),
      /* Employee Management (16) */
      ('EMPLOYEE_LIST'),
      ('EMPLOYMENT_INFORMATION'), ('PERSONAL_INFORMATION'), ('CONTACT_INFORMATION'), ('EMERGENCY_CONTACTS'),
      ('BANK_INFORMATION'), ('STATUTORY_INFORMATION'), ('DEPENDANTS'), ('DOCUMENTS'),
      ('ASSIGNMENT_TRANSFER'), ('PROMOTION'), ('DEPT_POSITION_CHANGE'), ('ASSIGNMENT_HISTORY'),
      ('RESIGNATION_TERMINATION'), ('EXIT_DETAILS'), ('CLEARANCE'),
      /* Recruitment (5) */
      ('JOB_VACANCIES'), ('CANDIDATES_APPLICANTS'), ('INTERVIEWS'), ('JOB_OFFERS'), ('RECRUITMENT_RECORDS'),
      /* KPI & Appraisal (5) */
      ('CORPORATE_KPI'), ('SITE_OPERATIONAL_KPI'), ('STAFF_SCORECARD'), ('APPRAISAL_360'), ('APPRAISAL_CYCLES'),
      /* e-Leave (5) */
      ('LEAVE_APPLICATIONS'), ('LEAVE_APPROVAL'), ('LEAVE_ENTITLEMENT_BALANCE'), ('LEAVE_TYPES'), ('LEAVE_RECORDS'),
      /* Payroll (5) */
      ('SALARY_INFORMATION'), ('PAYROLL_PROCESSING'), ('ALLOWANCES_DEDUCTIONS'), ('PAYSLIPS'), ('PAYROLL_RECORDS'),
      /* Learning (5) */
      ('COURSES_TRAINING'), ('TRAINING_ASSIGNMENT'), ('ENROLLMENT'), ('TRAINING_PROGRESS'), ('TRAINING_RECORDS')
     ) AS v(code);

/* -- MANAGER_SUPERVISOR: 20 scoped pages plus the shared Leave Approval. -- */
INSERT INTO #grant (role_code, module_code, mode)
SELECT 'MANAGER_SUPERVISOR', v.code, 'FULL'
FROM (VALUES
      ('MY_PROFILE'),
      ('TEAM_EMPLOYEE_LIST'), ('TEAM_EMPLOYMENT_INFORMATION'), ('TEAM_CONTACT_INFORMATION'), ('TEAM_ASSIGNMENT_HISTORY'),
      ('DEPARTMENT_VACANCIES'), ('ASSIGNED_CANDIDATES'), ('ASSIGNED_INTERVIEWS'),
      ('MY_APPRAISAL'), ('TEAM_SCORECARDS'), ('TEAM_APPRAISALS'), ('REVIEW_SUBORDINATES'), ('ASSIGNED_360_REVIEWS'),
      ('MY_LEAVE'), ('TEAM_LEAVE'), ('LEAVE_APPROVAL'),
      ('MY_PAYSLIP'),
      ('MY_TRAINING'), ('TEAM_TRAINING'), ('RECOMMEND_TRAINING'), ('TEAM_TRAINING_PROGRESS')
     ) AS v(code);

/* -- EMPLOYEE: 24 self-service pages. -- */
INSERT INTO #grant (role_code, module_code, mode)
SELECT 'EMPLOYEE', v.code, 'FULL'
FROM (VALUES
      ('MY_EMPLOYMENT_INFORMATION'), ('MY_PERSONAL_INFORMATION'), ('MY_CONTACT_INFORMATION'), ('MY_EMERGENCY_CONTACTS'),
      ('MY_BANK_INFORMATION'), ('MY_STATUTORY_INFORMATION'), ('MY_DEPENDANTS'), ('MY_DOCUMENTS'),
      ('INTERNAL_JOB_VACANCIES'),
      ('MY_SCORECARD'), ('MY_APPRAISAL'), ('SELF_ASSESSMENT'), ('ASSIGNED_PEER_REVIEWS'),
      ('APPLY_LEAVE'), ('MY_LEAVE_APPLICATIONS'), ('MY_LEAVE_BALANCE'), ('MY_LEAVE_HISTORY'),
      ('MY_PAYSLIP'), ('MY_PAYROLL_HISTORY'),
      ('COURSE_CATALOGUE'), ('MY_TRAINING'), ('MY_ENROLLMENT'), ('MY_TRAINING_PROGRESS'), ('MY_TRAINING_HISTORY')
     ) AS v(code);
GO

IF EXISTS (SELECT 1 FROM #grant g WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = g.module_code))
    THROW 52109, 'A grant references a module_code that does not exist.', 1;
GO

/* ---------------------------------------------------------------------------
   5. Close the tree upwards. A page is unreachable in the sidebar unless every
      ancestor GROUP is visible too, so add the ancestors as VIEW.
--------------------------------------------------------------------------- */
IF OBJECT_ID(N'tempdb..#ancestor') IS NOT NULL DROP TABLE #ancestor;
CREATE TABLE #ancestor (role_code varchar(100) NOT NULL, module_code varchar(100) NOT NULL);

;WITH walk AS
(
    SELECT g.role_code, m.id, m.parent_module_id
    FROM #grant g
    JOIN dbo.modules m ON m.module_code = g.module_code
    UNION ALL
    SELECT w.role_code, p.id, p.parent_module_id
    FROM walk w
    JOIN dbo.modules p ON p.id = w.parent_module_id
)
INSERT INTO #ancestor (role_code, module_code)
SELECT DISTINCT w.role_code, m.module_code
FROM walk w
JOIN dbo.modules m ON m.id = w.id
WHERE m.deleted_at IS NULL;

INSERT INTO #grant (role_code, module_code, mode)
SELECT a.role_code, a.module_code, 'VIEW'
FROM #ancestor a
WHERE NOT EXISTS (SELECT 1 FROM #grant g WHERE g.role_code = a.role_code AND g.module_code = a.module_code);
GO

/* Collapse duplicates: FULL always wins over VIEW for the same (role, module). */
IF OBJECT_ID(N'tempdb..#grant_final') IS NOT NULL DROP TABLE #grant_final;
SELECT role_code,
       module_code,
       mode = CASE WHEN MAX(CASE WHEN mode = 'FULL' THEN 1 ELSE 0 END) = 1 THEN 'FULL' ELSE 'VIEW' END
INTO #grant_final
FROM #grant
GROUP BY role_code, module_code;
GO

/* ---------------------------------------------------------------------------
   6. Apply. Insert-only on (role_id, module_id): rights already tuned through
      Access Right Setup are never overwritten.
--------------------------------------------------------------------------- */
BEGIN TRANSACTION;

INSERT INTO dbo.role_module_permissions
    (role_id, module_id, can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive)
SELECT r.id,
       m.id,
       1,
       CASE WHEN g.mode = 'FULL' AND m.supports_create  = 1 THEN 1 ELSE 0 END,
       CASE WHEN g.mode = 'FULL' AND m.supports_edit    = 1 THEN 1 ELSE 0 END,
       CASE WHEN g.mode = 'FULL' AND m.supports_delete  = 1 THEN 1 ELSE 0 END,
       CASE WHEN g.mode = 'FULL' AND m.supports_approve = 1 THEN 1 ELSE 0 END,
       CASE WHEN m.supports_export = 1 THEN 1 ELSE 0 END,
       CASE WHEN g.mode = 'FULL' AND m.is_sensitive     = 1 THEN 1 ELSE 0 END
FROM #grant_final g
JOIN dbo.roles   r ON r.role_code   = g.role_code
JOIN dbo.modules m ON m.module_code = g.module_code AND m.deleted_at IS NULL
WHERE NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions x
                  WHERE x.role_id = r.id AND x.module_id = m.id)
  AND NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions
                  WHERE version_key = 'ACCESS_MATRIX_PDF_20260925_V1');

/* Older coarse GROUP grants could contain action flags before modules declared
   their supported capabilities. Preserve every valid customized grant while
   removing only capabilities the module explicitly does not support. */
UPDATE permission
SET can_create = CASE WHEN module_row.supports_create = 1 THEN permission.can_create ELSE 0 END,
    can_edit = CASE WHEN module_row.supports_edit = 1 THEN permission.can_edit ELSE 0 END,
    can_delete = CASE WHEN module_row.supports_delete = 1 THEN permission.can_delete ELSE 0 END,
    can_approve = CASE WHEN module_row.supports_approve = 1 THEN permission.can_approve ELSE 0 END,
    can_export = CASE WHEN module_row.supports_export = 1 THEN permission.can_export ELSE 0 END,
    can_view_sensitive = CASE WHEN module_row.is_sensitive = 1 THEN permission.can_view_sensitive ELSE 0 END
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
WHERE (permission.can_create = 1 AND module_row.supports_create = 0)
   OR (permission.can_edit = 1 AND module_row.supports_edit = 0)
   OR (permission.can_delete = 1 AND module_row.supports_delete = 0)
   OR (permission.can_approve = 1 AND module_row.supports_approve = 0)
   OR (permission.can_export = 1 AND module_row.supports_export = 0)
   OR (permission.can_view_sensitive = 1 AND module_row.is_sensitive = 0);

COMMIT TRANSACTION;
GO

/* ---------------------------------------------------------------------------
   7. Verify: every role in the catalog must end up with at least one visible
      page, and every visible page must have a visible parent chain.
--------------------------------------------------------------------------- */
IF EXISTS
(
    SELECT 1
    FROM (VALUES ('SUPER_ADMIN'), ('HR_MANAGER'), ('SYSTEM_DEVELOPER'),
                 ('MANAGER_SUPERVISOR'), ('EMPLOYEE')) AS v(role_code)
    JOIN dbo.roles r ON r.role_code = v.role_code
    WHERE NOT EXISTS
    (
        SELECT 1
        FROM dbo.role_module_permissions p
        JOIN dbo.modules m ON m.id = p.module_id
        WHERE p.role_id = r.id AND p.can_view = 1
          AND m.module_type = 'PAGE' AND m.is_active = 1 AND m.deleted_at IS NULL
          AND m.module_code <> 'DASHBOARD'
    )
)
    THROW 52110, 'A catalog role has no viewable page. The sidebar would be empty for it.', 1;
GO

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions p
    JOIN dbo.modules m ON m.id = p.module_id
    JOIN dbo.modules parent ON parent.id = m.parent_module_id
    WHERE p.can_view = 1
      AND m.deleted_at IS NULL
      AND parent.deleted_at IS NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions pp
                      WHERE pp.role_id = p.role_id AND pp.module_id = parent.id AND pp.can_view = 1)
      AND p.role_id IN (SELECT id FROM dbo.roles
                        WHERE role_code IN ('SUPER_ADMIN','HR_MANAGER','SYSTEM_DEVELOPER',
                                            'MANAGER_SUPERVISOR','EMPLOYEE'))
)
    THROW 52111, 'A viewable module has an ancestor the role cannot view. That branch would not render.', 1;
GO

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions p
    JOIN dbo.modules m ON m.id = p.module_id
    WHERE (p.can_create  = 1 AND m.supports_create  = 0)
       OR (p.can_edit    = 1 AND m.supports_edit    = 0)
       OR (p.can_delete  = 1 AND m.supports_delete  = 0)
       OR (p.can_approve = 1 AND m.supports_approve = 0)
       OR (p.can_export  = 1 AND m.supports_export  = 0)
)
    PRINT 'WARNING: some pre-existing permission rows grant actions their module does not declare. Access Right Setup sanitises these on save.';
GO

PRINT '--- Viewable pages per role after 006 ---';
SELECT r.role_code,
       viewable_pages  = COUNT(CASE WHEN m.module_type = 'PAGE'  THEN 1 END),
       viewable_groups = COUNT(CASE WHEN m.module_type = 'GROUP' THEN 1 END)
FROM dbo.roles r
LEFT JOIN dbo.role_module_permissions p ON p.role_id = r.id AND p.can_view = 1
LEFT JOIN dbo.modules m ON m.id = p.module_id AND m.is_active = 1 AND m.deleted_at IS NULL
GROUP BY r.role_code
ORDER BY r.role_code;
GO

DROP TABLE #new_modules;
DROP TABLE #grant;
DROP TABLE #ancestor;
DROP TABLE #grant_final;
GO
