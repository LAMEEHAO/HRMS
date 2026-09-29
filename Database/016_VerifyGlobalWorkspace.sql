SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.roles', N'can_access_global') IS NULL
    THROW 53200, 'roles.can_access_global is missing.', 1;
IF COL_LENGTH(N'dbo.modules', N'workspace_scope') IS NULL
    THROW 53201, 'modules.workspace_scope is missing.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE workspace_scope NOT IN ('GLOBAL_ONLY', 'COMPANY_ONLY', 'BOTH', 'SELF', 'TEAM')
)
    THROW 53202, 'One or more modules have an invalid workspace_scope.', 1;
IF NOT EXISTS
(
    SELECT 1 FROM dbo.roles
    WHERE role_code = 'SYSTEM_DEVELOPER' AND can_access_global = 1
      AND is_active = 1 AND deleted_at IS NULL
)
    THROW 53203, 'System Developer must retain Global Workspace recovery access.', 1;
IF NOT EXISTS
(
    SELECT 1 FROM dbo.roles
    WHERE role_code = 'SUPER_ADMIN' AND can_access_global = 1
      AND is_active = 1 AND deleted_at IS NULL
)
    THROW 53206, 'Super Admin should have Global Workspace access after setup.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('COMPANY', 'MODULE_SETUP', 'USER_GROUP_SETUP', 'COMPANY_ACCESS_SETUP')
      AND workspace_scope <> 'GLOBAL_ONLY'
)
    THROW 53207, 'A platform/company-directory module is not Global-only.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN ('MY_PROFILE', 'MY_PERSONAL_INFORMATION', 'MY_PAYSLIP')
      AND workspace_scope <> 'SELF'
)
    THROW 53208, 'A self-service module is not classified as SELF.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.companies
    WHERE id = 0 OR company_code IN ('GLOBAL', 'ALL')
)
    THROW 53204, 'Global Workspace must not be represented by a fake company row.', 1;
IF EXISTS
(
    SELECT role_id, module_id, company_id
    FROM dbo.role_module_permissions
    GROUP BY role_id, module_id, company_id
    HAVING COUNT(*) > 1
)
    THROW 53205, 'Duplicate scoped role-module permission rows were found.', 1;

PRINT 'Global/company workspace verification passed.';
GO
