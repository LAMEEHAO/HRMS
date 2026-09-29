SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN
        ('COMPANY', 'COMPANY_ACCESS_SETUP', 'MODULE_SETUP', 'USER_GROUP_SETUP',
         'ACCESS_RIGHT_SETUP', 'USER_ACCESS_GROUP_SETUP')
      AND (workspace_scope <> 'GLOBAL_ONLY' OR deleted_at IS NOT NULL)
)
    THROW 53400, 'A global administration page has the wrong workspace scope.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('BRANCH_SITE', 'DEPARTMENT', 'POSITION', 'JOB_GRADE',
                          'HR_REFERENCE_DATA', 'EMPLOYEE_LIST', 'PAYROLL_PROCESSING')
      AND workspace_scope <> 'COMPANY_ONLY'
      AND deleted_at IS NULL
)
    THROW 53401, 'A company-owned operational page is not Company-only.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('MY_PROFILE', 'MY_PERSONAL_INFORMATION', 'MY_PAYSLIP')
      AND workspace_scope <> 'SELF'
      AND deleted_at IS NULL
)
    THROW 53402, 'A self-service page is not SELF-scoped.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('SYSTEM_PARAMETER_SETUP', 'DASHBOARD')
      AND workspace_scope <> 'BOTH'
      AND deleted_at IS NULL
)
    THROW 53403, 'A mixed-scope page has the wrong workspace scope.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.companies
    WHERE id = 0 OR UPPER(company_code) IN ('GLOBAL', 'ALL')
)
    THROW 53404, 'Global Workspace must not be stored as a company.', 1;

PRINT 'Workspace scope boundary verification passed.';
GO
