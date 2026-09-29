/*
    Explicit Global and Company workspaces.

    This migration extends the existing role and module metadata. It does not
    create a fake company or duplicate any business/settings/access tables.
    A NULL company_id in an existing scoped table means the global definition;
    a real company_id means that company's configuration.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.roles', N'U') IS NULL OR OBJECT_ID(N'dbo.modules', N'U') IS NULL
    THROW 53100, 'roles/modules are missing. Run the baseline and module setup first.', 1;
GO

IF COL_LENGTH(N'dbo.roles', N'can_access_global') IS NULL
BEGIN
    ALTER TABLE dbo.roles ADD can_access_global bit NOT NULL
        CONSTRAINT DF_roles_can_access_global DEFAULT (0);
END;
GO

IF COL_LENGTH(N'dbo.modules', N'workspace_scope') IS NULL
BEGIN
    ALTER TABLE dbo.modules ADD workspace_scope varchar(20) NOT NULL
        CONSTRAINT DF_modules_workspace_scope DEFAULT ('BOTH');
END;
GO

IF NOT EXISTS
(
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.modules')
      AND name = N'CK_modules_workspace_scope'
)
BEGIN
    ALTER TABLE dbo.modules WITH CHECK ADD CONSTRAINT CK_modules_workspace_scope
        CHECK (workspace_scope IN ('GLOBAL_ONLY', 'COMPANY_ONLY', 'BOTH', 'SELF', 'TEAM'));
END;
GO

BEGIN TRANSACTION;

/* Global entry is a separately administered capability, not the older
   cross-company company-list capability. Keep a recovery administrator. */
UPDATE dbo.roles
SET can_access_global = CASE
        WHEN role_code IN ('SYSTEM_DEVELOPER', 'SUPER_ADMIN') THEN 1
        ELSE can_access_global
    END,
    updated_at = CASE
        WHEN role_code IN ('SYSTEM_DEVELOPER', 'SUPER_ADMIN') THEN sysdatetimeoffset()
        ELSE updated_at
    END
WHERE deleted_at IS NULL;

/* All existing administration/operational pages are meaningful in both
   workspaces unless explicitly classified below. */
UPDATE dbo.modules SET workspace_scope = 'BOTH';

/* Platform-wide definitions and company directory live only in Global. */
UPDATE dbo.modules
SET workspace_scope = 'GLOBAL_ONLY'
WHERE module_code IN
(
    'MODULE_SETUP', 'USER_GROUP_SETUP', 'COMPANY_ACCESS_SETUP', 'COMPANY'
);

/* A person's own functions never become an all-company list in Global. */
UPDATE dbo.modules
SET workspace_scope = 'SELF'
WHERE module_code IN
(
    'MY_PROFILE', 'MY_EMPLOYMENT_INFORMATION', 'MY_PERSONAL_INFORMATION',
    'MY_CONTACT_INFORMATION', 'MY_EMERGENCY_CONTACTS', 'MY_BANK_INFORMATION',
    'MY_STATUTORY_INFORMATION', 'MY_DEPENDANTS', 'MY_DOCUMENTS',
    'APPLY_LEAVE', 'MY_LEAVE_APPLICATIONS', 'MY_LEAVE_BALANCE', 'MY_LEAVE_HISTORY',
    'MY_LEAVE', 'MY_PAYSLIP', 'MY_PAYROLL_HISTORY', 'MY_SCORECARD', 'MY_APPRAISAL',
    'SELF_ASSESSMENT', 'ASSIGNED_PEER_REVIEWS', 'MY_ENROLLMENT', 'MY_TRAINING',
    'MY_TRAINING_PROGRESS', 'MY_TRAINING_HISTORY'
);

/* Manager/subordinate views require a selected operating company. */
UPDATE dbo.modules
SET workspace_scope = 'TEAM'
WHERE module_code IN
(
    'MY_TEAM', 'TEAM_EMPLOYEE_LIST', 'TEAM_EMPLOYMENT_INFORMATION',
    'TEAM_CONTACT_INFORMATION', 'TEAM_ASSIGNMENT_HISTORY', 'DEPARTMENT_VACANCIES',
    'ASSIGNED_CANDIDATES', 'ASSIGNED_INTERVIEWS', 'TEAM_SCORECARDS',
    'TEAM_APPRAISALS', 'REVIEW_SUBORDINATES', 'ASSIGNED_360_REVIEWS',
    'TEAM_LEAVE', 'TEAM_TRAINING', 'TEAM_TRAINING_PROGRESS', 'RECOMMEND_TRAINING'
);

UPDATE dbo.modules
SET workspace_scope = 'COMPANY_ONLY'
WHERE module_code IN ('SELF_SERVICE', 'INTERNAL_JOB_VACANCIES', 'COURSE_CATALOGUE');

COMMIT TRANSACTION;
GO

PRINT 'Global/company workspace metadata is ready.';
GO
