SET NOCOUNT ON;
GO

IF COL_LENGTH(N'dbo.roles', N'is_cross_company') IS NOT NULL
    THROW 53800, 'Legacy roles.is_cross_company still exists.', 1;
IF COL_LENGTH(N'dbo.roles', N'can_access_global') IS NOT NULL
    THROW 53801, 'Legacy roles.can_access_global still exists.', 1;
IF COL_LENGTH(N'dbo.modules', N'data_scope') IS NULL
    THROW 53802, 'modules.data_scope is missing.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE workspace_scope NOT IN ('SYSTEM', 'COMPANY')
       OR data_scope NOT IN ('ORGANIZATION', 'COMPANY', 'TEAM', 'SELF')
)
    THROW 53803, 'Invalid module ownership or data scope remains.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN
    (
        'COMPANY', 'COMPANY_ACCESS_SETUP', 'MODULE_SETUP',
        'USER_GROUP_SETUP', 'ACCESS_RIGHT_SETUP',
        'USER_ACCESS_GROUP_SETUP', 'SYSTEM_PARAMETER_SETUP'
    )
      AND workspace_scope <> 'SYSTEM'
)
    THROW 53804, 'A System Administration page is not SYSTEM owned.', 1;
IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions p
    JOIN dbo.modules m ON m.id = p.module_id
    WHERE m.workspace_scope = 'SYSTEM'
      AND p.company_id IS NOT NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions system_permission
          WHERE system_permission.company_id IS NULL
            AND system_permission.role_id = p.role_id
            AND system_permission.module_id = p.module_id
      )
)
    THROW 53806, 'A System Administration grant has no organisation-level permission row.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE data_scope = 'SELF' AND deleted_at IS NULL)
    THROW 53807, 'No SELF-scoped module remains after migration.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE data_scope = 'TEAM' AND deleted_at IS NULL)
    THROW 53808, 'No TEAM-scoped module remains after migration.', 1;
IF EXISTS
(
    SELECT 1 FROM dbo.companies
    WHERE UPPER(company_code) = 'GLOBAL' OR UPPER(company_name) LIKE 'GLOBAL%'
)
    THROW 53805, 'Global must not be stored as a company.', 1;

SELECT workspace_scope, data_scope, COUNT(*) AS module_count
FROM dbo.modules
WHERE deleted_at IS NULL
GROUP BY workspace_scope, data_scope
ORDER BY workspace_scope, data_scope;

PRINT 'System Administration/company context verification passed.';
GO
