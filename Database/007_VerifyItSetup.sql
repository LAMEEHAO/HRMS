/* HQ HRMS - read-only IT Setup and navigation integrity verification. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
    THROW 52700, 'dbo.modules is missing.', 1;
IF OBJECT_ID(N'dbo.roles', N'U') IS NULL
    THROW 52701, 'dbo.roles is missing.', 1;
IF OBJECT_ID(N'dbo.users', N'U') IS NULL OR OBJECT_ID(N'dbo.user_roles', N'U') IS NULL
    THROW 52702, 'User access-group tables are missing.', 1;
IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NULL
    THROW 52703, 'dbo.role_module_permissions is missing.', 1;
IF OBJECT_ID(N'dbo.audit_logs', N'U') IS NULL
    THROW 52704, 'dbo.audit_logs is missing.', 1;

IF COL_LENGTH(N'dbo.modules', N'module_type') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'route_slug') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'supports_create') IS NULL
   OR COL_LENGTH(N'dbo.modules', N'is_sensitive') IS NULL
    THROW 52705, 'Module Setup columns are incomplete. Run 005_ModuleSetup.sql.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'IT_SETUP')
   OR NOT EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug = 'module-setup')
   OR NOT EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug = 'user-group-setup')
   OR NOT EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug = 'access-right-setup')
   OR NOT EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug = 'user-access-group-setup')
    THROW 52706, 'Required IT Setup modules are not installed.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.modules child
    LEFT JOIN dbo.modules parent ON parent.id = child.parent_module_id
    WHERE child.parent_module_id IS NOT NULL AND parent.id IS NULL)
    THROW 52707, 'An orphan module parent relationship exists.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE (module_type = 'PAGE' AND NULLIF(LTRIM(RTRIM(route_slug)), '') IS NULL)
       OR (module_type = 'GROUP' AND route_slug IS NOT NULL))
    THROW 52708, 'A PAGE/GROUP module violates the route-slug rule.', 1;

IF EXISTS (
    SELECT route_slug FROM dbo.modules
    WHERE route_slug IS NOT NULL AND deleted_at IS NULL
    GROUP BY route_slug HAVING COUNT(*) > 1)
    THROW 52709, 'Duplicate active module route slugs exist.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.role_module_permissions permission
    LEFT JOIN dbo.roles role_row ON role_row.id = permission.role_id
    LEFT JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE role_row.id IS NULL OR module_row.id IS NULL)
    THROW 52710, 'An orphan role/module permission exists.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.role_module_permissions
    WHERE can_view = 0
      AND (can_create = 1 OR can_edit = 1 OR can_delete = 1 OR can_approve = 1
           OR can_export = 1 OR can_view_sensitive = 1))
    THROW 52711, 'A permission grants an action without view access.', 1;

IF EXISTS (
    SELECT 1 FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE (permission.can_create = 1 AND module_row.supports_create = 0)
       OR (permission.can_edit = 1 AND module_row.supports_edit = 0)
       OR (permission.can_delete = 1 AND module_row.supports_delete = 0)
       OR (permission.can_approve = 1 AND module_row.supports_approve = 0)
       OR (permission.can_export = 1 AND module_row.supports_export = 0)
       OR (permission.can_view_sensitive = 1 AND module_row.is_sensitive = 0))
    THROW 52712, 'A permission exceeds its module action capabilities.', 1;

PRINT 'IT Setup verification passed.';
GO
