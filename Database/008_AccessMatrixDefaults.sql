/* HQ HRMS - one-time reconciliation of the PDF access matrix.

   Profiles applied:
     SYSTEM_DEVELOPER, SUPER_ADMIN, HR_MANAGER, MANAGER_SUPERVISOR, EMPLOYEE.
   CANDIDATE is kept dashboard-only because the supplied matrix does not define
   a candidate profile. Legacy groups with no assigned users are untouched.

   FULL grants every capability that the module declares. VIEW grants view only.
   Parent groups are added automatically, so every visible page has a complete
   visible path in the sidebar.
*/
SET NOCOUNT ON;

SET XACT_ABORT ON;

SET QUOTED_IDENTIFIER ON;

IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.hrms_setup_versions (
            version_key VARCHAR (100)  NOT NULL CONSTRAINT PK_hrms_setup_versions PRIMARY KEY,
            applied_at  DATETIMEOFFSET CONSTRAINT DF_hrms_setup_versions_applied_at DEFAULT sysdatetimeoffset() NOT NULL
        );
    END

IF EXISTS (SELECT 1
           FROM   dbo.hrms_setup_versions
           WHERE  version_key = 'ACCESS_MATRIX_PDF_20260925_V1')
    BEGIN
        PRINT 'Access matrix defaults already applied; keeping administrator changes.';
        RETURN;
    END

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
   OR OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 52500, 'Module or permission tables are missing. Run the earlier database setup scripts first.', 1;

CREATE TABLE #scoped_module (
    module_code VARCHAR (100) NOT NULL PRIMARY KEY
);

INSERT  INTO #scoped_module (
    module_code
)
VALUES                      ('MY_PROFILE'),
                            ('SELF_SERVICE'),
                            ('MY_EMPLOYMENT_INFORMATION'),
                            ('MY_PERSONAL_INFORMATION'),
                            ('MY_CONTACT_INFORMATION'),
                            ('MY_EMERGENCY_CONTACTS'),
                            ('MY_BANK_INFORMATION'),
                            ('MY_STATUTORY_INFORMATION'),
                            ('MY_DEPENDANTS'),
                            ('MY_DOCUMENTS'),
                            ('MY_TEAM'),
                            ('TEAM_EMPLOYEE_LIST'),
                            ('TEAM_EMPLOYMENT_INFORMATION'),
                            ('TEAM_CONTACT_INFORMATION'),
                            ('TEAM_ASSIGNMENT_HISTORY'),
                            ('INTERNAL_JOB_VACANCIES'),
                            ('DEPARTMENT_VACANCIES'),
                            ('ASSIGNED_CANDIDATES'),
                            ('ASSIGNED_INTERVIEWS'),
                            ('MY_SCORECARD'),
                            ('MY_APPRAISAL'),
                            ('SELF_ASSESSMENT'),
                            ('ASSIGNED_PEER_REVIEWS'),
                            ('TEAM_SCORECARDS'),
                            ('TEAM_APPRAISALS'),
                            ('REVIEW_SUBORDINATES'),
                            ('ASSIGNED_360_REVIEWS'),
                            ('APPLY_LEAVE'),
                            ('MY_LEAVE_APPLICATIONS'),
                            ('MY_LEAVE_BALANCE'),
                            ('MY_LEAVE_HISTORY'),
                            ('MY_LEAVE'),
                            ('TEAM_LEAVE'),
                            ('MY_PAYSLIP'),
                            ('MY_PAYROLL_HISTORY'),
                            ('COURSE_CATALOGUE'),
                            ('MY_TRAINING'),
                            ('MY_ENROLLMENT'),
                            ('MY_TRAINING_PROGRESS'),
                            ('MY_TRAINING_HISTORY'),
                            ('TEAM_TRAINING'),
                            ('RECOMMEND_TRAINING'),
                            ('TEAM_TRAINING_PROGRESS');

CREATE TABLE #grant_raw (
    role_code   VARCHAR (100) NOT NULL,
    module_code VARCHAR (100) NOT NULL,
    mode        VARCHAR (4)   NOT NULL
);

/* All six assigned profiles can reach their dashboard. */
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT role_code,
       'DASHBOARD',
       'VIEW'
FROM   (VALUES ('SYSTEM_DEVELOPER'), ('SUPER_ADMIN'), ('HR_MANAGER'), ('MANAGER_SUPERVISOR'), ('EMPLOYEE'), ('CANDIDATE')) AS role_list(role_code);

/* Super Admin: organisation-wide administration, without duplicate self/team pages. */
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'SUPER_ADMIN',
       module_row.module_code,
       'FULL'
FROM   dbo.modules AS module_row
WHERE  module_row.deleted_at IS NULL
       AND module_row.module_code <> 'DASHBOARD'
       AND NOT EXISTS (SELECT 1
                       FROM   #scoped_module AS scoped
                       WHERE  scoped.module_code = module_row.module_code);

/* System Developer: full technical setup, read-only support elsewhere. */
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'SYSTEM_DEVELOPER',
       module_row.module_code,
       'VIEW'
FROM   dbo.modules AS module_row
WHERE  module_row.deleted_at IS NULL
       AND module_row.module_code <> 'DASHBOARD'
       AND NOT EXISTS (SELECT 1
                       FROM   #scoped_module AS scoped
                       WHERE  scoped.module_code = module_row.module_code);

INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'SYSTEM_DEVELOPER',
       technical.module_code,
       'FULL'
FROM   (VALUES ('SYSTEM'), ('IT_SETUP'), ('MODULE_SETUP'), ('USER_GROUP_SETUP'), ('ACCESS_RIGHT_SETUP'), ('USER_ACCESS_GROUP_SETUP'), ('SYSTEM_PARAMETER_SETUP')) AS technical(module_code);

/* HR Manager: HR/business administration plus the PDF's limited IT visibility. */
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'HR_MANAGER',
       module_row.module_code,
       'FULL'
FROM   dbo.modules AS module_row
WHERE  module_row.deleted_at IS NULL
       AND module_row.module_code <> 'DASHBOARD'
       AND NOT EXISTS (SELECT 1
                       FROM   #scoped_module AS scoped
                       WHERE  scoped.module_code = module_row.module_code)
       AND module_row.module_code NOT IN ('IT_SETUP', 'MODULE_SETUP', 'USER_GROUP_SETUP', 'ACCESS_RIGHT_SETUP', 'USER_ACCESS_GROUP_SETUP', 'SYSTEM_PARAMETER_SETUP');

INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'HR_MANAGER',
       technical.module_code,
       'VIEW'
FROM   (VALUES ('MODULE_SETUP'), ('USER_GROUP_SETUP'), ('ACCESS_RIGHT_SETUP'), ('USER_ACCESS_GROUP_SETUP'), ('SYSTEM_PARAMETER_SETUP')) AS technical(module_code);

/* Manager / Supervisor: own/team workflows plus the relevant HR structure pages. */
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'MANAGER_SUPERVISOR',
       scoped.module_code,
       scoped.mode
FROM   (VALUES ('MY_PROFILE', 'FULL'), ('TEAM_EMPLOYEE_LIST', 'FULL'), ('TEAM_EMPLOYMENT_INFORMATION', 'FULL'), ('TEAM_CONTACT_INFORMATION', 'FULL'), ('TEAM_ASSIGNMENT_HISTORY', 'FULL'), ('DEPARTMENT_VACANCIES', 'FULL'), ('ASSIGNED_CANDIDATES', 'FULL'), ('ASSIGNED_INTERVIEWS', 'FULL'), ('MY_APPRAISAL', 'FULL'), ('TEAM_SCORECARDS', 'FULL'), ('TEAM_APPRAISALS', 'FULL'), ('REVIEW_SUBORDINATES', 'FULL'), ('ASSIGNED_360_REVIEWS', 'FULL'), ('MY_LEAVE', 'FULL'), ('TEAM_LEAVE', 'FULL'), ('LEAVE_APPROVAL', 'FULL'), ('MY_PAYSLIP', 'FULL'), ('MY_TRAINING', 'FULL'), ('TEAM_TRAINING', 'FULL'), ('RECOMMEND_TRAINING', 'FULL'), ('TEAM_TRAINING_PROGRESS', 'FULL'), ('BRANCH_SITE', 'VIEW'), ('DEPARTMENT', 'VIEW'), ('POSITION', 'VIEW'), ('JOB_GRADE', 'VIEW')) AS scoped(module_code, mode);

/* Employee: self-service only. */
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT 'EMPLOYEE',
       scoped.module_code,
       'FULL'
FROM   (VALUES ('MY_EMPLOYMENT_INFORMATION'), ('MY_PERSONAL_INFORMATION'), ('MY_CONTACT_INFORMATION'), ('MY_EMERGENCY_CONTACTS'), ('MY_BANK_INFORMATION'), ('MY_STATUTORY_INFORMATION'), ('MY_DEPENDANTS'), ('MY_DOCUMENTS'), ('INTERNAL_JOB_VACANCIES'), ('MY_SCORECARD'), ('MY_APPRAISAL'), ('SELF_ASSESSMENT'), ('ASSIGNED_PEER_REVIEWS'), ('APPLY_LEAVE'), ('MY_LEAVE_APPLICATIONS'), ('MY_LEAVE_BALANCE'), ('MY_LEAVE_HISTORY'), ('MY_PAYSLIP'), ('MY_PAYROLL_HISTORY'), ('COURSE_CATALOGUE'), ('MY_TRAINING'), ('MY_ENROLLMENT'), ('MY_TRAINING_PROGRESS'), ('MY_TRAINING_HISTORY')) AS scoped(module_code);

IF EXISTS (SELECT 1
           FROM   #grant_raw AS grant_row
           WHERE  NOT EXISTS (SELECT 1
                              FROM   dbo.roles AS role_row
                              WHERE  role_row.role_code = grant_row.role_code
                                     AND role_row.deleted_at IS NULL)
                  OR NOT EXISTS (SELECT 1
                                 FROM   dbo.modules AS module_row
                                 WHERE  module_row.module_code = grant_row.module_code
                                        AND module_row.deleted_at IS NULL))
    THROW 52501, 'The access matrix references a role or module that does not exist.', 1
    /* Close every visible branch upward. */;

WITH ancestor_walk
AS   (SELECT grant_row.role_code,
             module_row.id,
             module_row.parent_module_id
      FROM   #grant_raw AS grant_row
             INNER JOIN
             dbo.modules AS module_row
             ON module_row.module_code = grant_row.module_code
      UNION ALL
      SELECT walk.role_code,
             parent.id,
             parent.parent_module_id
      FROM   ancestor_walk AS walk
             INNER JOIN
             dbo.modules AS parent
             ON parent.id = walk.parent_module_id)
INSERT INTO #grant_raw (
    role_code,
    module_code,
    mode
)
SELECT DISTINCT walk.role_code,
                module_row.module_code,
                'VIEW'
FROM   ancestor_walk AS walk
       INNER JOIN
       dbo.modules AS module_row
       ON module_row.id = walk.id
WHERE  module_row.deleted_at IS NULL;

SELECT   role_code,
         module_code,
         CASE WHEN MAX(CASE WHEN mode = 'FULL' THEN 1 ELSE 0 END) = 1 THEN 'FULL' ELSE 'VIEW' END AS mode
INTO     #grant_final
FROM     #grant_raw
GROUP BY role_code, module_code;

BEGIN TRANSACTION;

/* Rebuild only the global template. Company-specific matrices are live tenant
   configuration and must survive repeatable database setup runs. */
IF COL_LENGTH(N'dbo.role_module_permissions', N'company_id') IS NULL
    BEGIN
        DELETE permission
        FROM   dbo.role_module_permissions AS permission
               INNER JOIN
               dbo.roles AS role_row
               ON role_row.id = permission.role_id
        WHERE  role_row.role_code IN ('SYSTEM_DEVELOPER', 'SUPER_ADMIN', 'HR_MANAGER', 'MANAGER_SUPERVISOR', 'EMPLOYEE', 'CANDIDATE');
    END
ELSE
    BEGIN
        EXECUTE sys.sp_executesql N'
        DELETE permission
        FROM dbo.role_module_permissions permission
        JOIN dbo.roles role_row ON role_row.id = permission.role_id
        WHERE permission.company_id IS NULL
          AND role_row.role_code IN
              (''SYSTEM_DEVELOPER'', ''SUPER_ADMIN'', ''HR_MANAGER'', ''MANAGER_SUPERVISOR'', ''EMPLOYEE'', ''CANDIDATE'');';
    END

INSERT INTO dbo.role_module_permissions (
    role_id,
    module_id,
    can_view,
    can_create,
    can_edit,
    can_delete,
    can_approve,
    can_export,
    can_view_sensitive
)
SELECT role_row.id,
       module_row.id,
       1,
       CASE WHEN grant_row.mode = 'FULL'
                 AND module_row.supports_create = 1 THEN 1 ELSE 0 END,
       CASE WHEN grant_row.mode = 'FULL'
                 AND module_row.supports_edit = 1 THEN 1 ELSE 0 END,
       CASE WHEN grant_row.mode = 'FULL'
                 AND module_row.supports_delete = 1 THEN 1 ELSE 0 END,
       CASE WHEN grant_row.mode = 'FULL'
                 AND module_row.supports_approve = 1 THEN 1 ELSE 0 END,
       CASE WHEN grant_row.mode = 'FULL'
                 AND module_row.supports_export = 1 THEN 1 ELSE 0 END,
       CASE WHEN grant_row.mode = 'FULL'
                 AND module_row.is_sensitive = 1 THEN 1 ELSE 0 END
FROM   #grant_final AS grant_row
       INNER JOIN
       dbo.roles AS role_row
       ON role_row.role_code = grant_row.role_code
          AND role_row.deleted_at IS NULL
       INNER JOIN
       dbo.modules AS module_row
       ON module_row.module_code = grant_row.module_code
          AND module_row.deleted_at IS NULL;

INSERT  INTO dbo.hrms_setup_versions (
    version_key
)
VALUES                               ('ACCESS_MATRIX_PDF_20260925_V1');

COMMIT TRANSACTION;

IF EXISTS (SELECT 1
           FROM   dbo.role_module_permissions AS permission
                  INNER JOIN
                  dbo.modules AS module_row
                  ON module_row.id = permission.module_id
                  INNER JOIN
                  dbo.modules AS parent
                  ON parent.id = module_row.parent_module_id
                  INNER JOIN
                  dbo.roles AS role_row
                  ON role_row.id = permission.role_id
           WHERE  permission.can_view = 1
                  AND role_row.role_code IN ('SYSTEM_DEVELOPER', 'SUPER_ADMIN', 'HR_MANAGER', 'MANAGER_SUPERVISOR', 'EMPLOYEE', 'CANDIDATE')
                  AND NOT EXISTS (SELECT 1
                                  FROM   dbo.role_module_permissions AS parent_permission
                                  WHERE  parent_permission.role_id = permission.role_id
                                         AND parent_permission.module_id = parent.id
                                         AND parent_permission.can_view = 1))
    THROW 52502, 'A visible module is missing a visible parent after access-matrix setup.', 1;

PRINT 'PDF access matrix applied to the six user groups that currently have members.';