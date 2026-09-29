/*
    Final workspace boundary classification.

    Global is an operating scope, never a company row. Platform administration
    and company directory pages are Global-only. Operational HR records require
    a real company. SELF pages remain available in either workspace but continue
    to resolve the signed-in employee on the server.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.modules', N'workspace_scope') IS NULL
    THROW 53300, 'modules.workspace_scope is missing. Run 015_GlobalWorkspace.sql first.', 1;
GO

BEGIN TRANSACTION;

/* Groups are containers. Empty groups are removed by navigation building, so
   BOTH lets a group carry whichever eligible child pages remain in each mode. */
UPDATE dbo.modules
SET workspace_scope = CASE WHEN module_type = 'GROUP' THEN 'BOTH' ELSE 'COMPANY_ONLY' END
WHERE deleted_at IS NULL;

/* Platform and organisation-wide administration. */
UPDATE dbo.modules
SET workspace_scope = 'GLOBAL_ONLY'
WHERE module_code IN
(
    'COMPANY', 'COMPANY_ACCESS_SETUP', 'MODULE_SETUP',
    'USER_GROUP_SETUP', 'ACCESS_RIGHT_SETUP', 'USER_ACCESS_GROUP_SETUP'
)
AND deleted_at IS NULL;

/* Safe settings support global templates plus explicit company overrides. */
UPDATE dbo.modules
SET workspace_scope = 'BOTH'
WHERE module_code IN ('DASHBOARD', 'SYSTEM_PARAMETER_SETUP')
AND deleted_at IS NULL;

/* Self-service always resolves the current account -> employee relationship. */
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
)
AND deleted_at IS NULL;

/* Team pages require the manager's active company boundary. */
UPDATE dbo.modules
SET workspace_scope = 'TEAM'
WHERE module_code IN
(
    'MY_TEAM', 'TEAM_EMPLOYEE_LIST', 'TEAM_EMPLOYMENT_INFORMATION',
    'TEAM_CONTACT_INFORMATION', 'TEAM_ASSIGNMENT_HISTORY', 'DEPARTMENT_VACANCIES',
    'ASSIGNED_CANDIDATES', 'ASSIGNED_INTERVIEWS', 'TEAM_SCORECARDS',
    'TEAM_APPRAISALS', 'REVIEW_SUBORDINATES', 'ASSIGNED_360_REVIEWS',
    'TEAM_LEAVE', 'TEAM_TRAINING', 'TEAM_TRAINING_PROGRESS', 'RECOMMEND_TRAINING'
)
AND deleted_at IS NULL;

COMMIT TRANSACTION;
GO

PRINT 'Workspace scope boundaries are classified.';
GO
