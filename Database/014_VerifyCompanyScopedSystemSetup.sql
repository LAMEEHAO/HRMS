/* Read-only verification of company isolation for IT Setup and HR Setup. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.role_module_permissions', N'company_id') IS NULL
    THROW 53020, 'role_module_permissions.company_id is missing.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM sys.foreign_keys
    WHERE parent_object_id = OBJECT_ID(N'dbo.role_module_permissions')
      AND name = N'FK_role_module_permissions_company'
)
    THROW 53021, 'The company foreign key for role permissions is missing.', 1;

IF EXISTS
(
    SELECT company_id, role_id, module_id
    FROM dbo.role_module_permissions
    WHERE company_id IS NOT NULL
    GROUP BY company_id, role_id, module_id
    HAVING COUNT(*) > 1
)
    THROW 53022, 'Duplicate company-specific access rights exist.', 1;

IF EXISTS
(
    SELECT company_id, setting_key
    FROM dbo.system_settings
    WHERE company_id IS NOT NULL AND deleted_at IS NULL
    GROUP BY company_id, setting_key
    HAVING COUNT(*) > 1
)
    THROW 53023, 'Duplicate active company-specific system parameters exist.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.companies company_row
    WHERE company_row.is_active = 1
      AND company_row.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions permission
          WHERE permission.company_id = company_row.id
      )
)
    THROW 53024, 'An active company has no company-specific access matrix.', 1;

DECLARE @required_parameters TABLE (setting_key varchar(150) NOT NULL PRIMARY KEY);
INSERT INTO @required_parameters(setting_key) VALUES
    ('parameter.system_name'),
    ('parameter.employee_id_prefix'),
    ('parameter.default_company'),
    ('parameter.default_country'),
    ('parameter.default_currency'),
    ('parameter.date_format'),
    ('parameter.default_page_size'),
    ('parameter.session_timeout'),
    ('parameter.default_leave_year');

IF EXISTS
(
    SELECT 1
    FROM dbo.companies company_row
    CROSS JOIN @required_parameters required
    WHERE company_row.is_active = 1
      AND company_row.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.system_settings setting_row
          WHERE setting_row.company_id = company_row.id
            AND setting_row.setting_key = required.setting_key
            AND setting_row.deleted_at IS NULL
            AND setting_row.is_sensitive = 0
            AND ISJSON(setting_row.value_json) = 1
      )
)
    THROW 53025, 'An active company is missing a safe system parameter.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.system_settings setting_row
    WHERE setting_row.company_id IS NOT NULL
      AND setting_row.setting_key = 'parameter.default_company'
      AND setting_row.deleted_at IS NULL
      AND TRY_CONVERT(bigint, JSON_VALUE(setting_row.value_json, '$.value')) <> setting_row.company_id
)
    THROW 53026, 'A company Default Company parameter points to another company.', 1;

PRINT 'Company-scoped System Setup verification passed.';
GO
