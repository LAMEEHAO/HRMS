/* Read-only verification for company access and active-company selection. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.user_company_access', N'U') IS NULL
    THROW 52920, 'dbo.user_company_access is missing.', 1;
IF COL_LENGTH(N'dbo.roles', N'is_cross_company') IS NULL
    THROW 52921, 'dbo.roles.is_cross_company is missing.', 1;

IF NOT EXISTS
(
    SELECT 1
    FROM dbo.user_company_access access_row
    JOIN dbo.users user_row ON user_row.id = access_row.user_id
    JOIN dbo.companies company_row ON company_row.id = access_row.company_id
)
    PRINT 'Company access is ready; no explicit user-company assignment is currently required.';

IF EXISTS
(
    SELECT user_id, company_id
    FROM dbo.user_company_access
    GROUP BY user_id, company_id
    HAVING COUNT(*) > 1
)
    THROW 52922, 'Duplicate user/company access rows exist.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.user_company_access
    WHERE valid_from IS NOT NULL AND valid_until IS NOT NULL AND valid_until < valid_from
)
    THROW 52923, 'A company access end date is before its start date.', 1;

IF EXISTS
(
    SELECT user_id
    FROM dbo.user_company_access
    WHERE is_default = 1
    GROUP BY user_id
    HAVING COUNT(*) > 1
)
    THROW 52924, 'A user has more than one default company assignment.', 1;

IF NOT EXISTS
(
    SELECT 1
    FROM dbo.modules page_row
    JOIN dbo.modules parent_row ON parent_row.id = page_row.parent_module_id
    WHERE page_row.module_code = 'COMPANY_ACCESS_SETUP'
      AND page_row.route_slug = 'company-access-setup'
      AND page_row.module_type = 'PAGE'
      AND page_row.is_active = 1
      AND page_row.deleted_at IS NULL
      AND parent_row.module_code = 'IT_SETUP'
      AND parent_row.deleted_at IS NULL
)
    THROW 52925, 'Company Access Setup is missing, inactive, or outside IT Setup.', 1;

IF EXISTS
(
    SELECT 1
    FROM (VALUES ('SYSTEM_DEVELOPER'), ('SUPER_ADMIN')) required(role_code)
    LEFT JOIN dbo.roles role_row
      ON role_row.role_code = required.role_code AND role_row.deleted_at IS NULL
    LEFT JOIN dbo.modules module_row
      ON module_row.module_code = 'COMPANY_ACCESS_SETUP' AND module_row.deleted_at IS NULL
    LEFT JOIN dbo.role_module_permissions permission
      ON permission.role_id = role_row.id AND permission.module_id = module_row.id
    WHERE permission.id IS NULL OR permission.can_view = 0
)
    THROW 52926, 'System Developer or Super Admin cannot view Company Access Setup.', 1;

PRINT 'Company context verification passed.';
GO
