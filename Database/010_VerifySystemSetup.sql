/*
    Read-only functional integrity checks for the implemented System Setup area.
    This verifies the database contract used by all five IT Setup pages and all
    six HR Setup master pages. It is safe to run repeatedly.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

DECLARE @required_tables TABLE (table_name sysname NOT NULL PRIMARY KEY);
INSERT INTO @required_tables(table_name) VALUES
    (N'modules'), (N'roles'), (N'users'), (N'user_roles'),
    (N'role_module_permissions'), (N'audit_logs'), (N'system_settings'),
    (N'companies'), (N'branches'), (N'departments'), (N'positions'),
    (N'job_grades'), (N'company_job_grades'),
    (N'reference_types'), (N'reference_values');

IF EXISTS (
    SELECT 1 FROM @required_tables required
    WHERE OBJECT_ID(N'dbo.' + required.table_name, N'U') IS NULL)
    THROW 52800, 'A database table required by System Setup is missing.', 1;

IF EXISTS
(
    SELECT 1
    FROM @required_tables required
    JOIN sys.tables table_row
      ON table_row.object_id = OBJECT_ID(N'dbo.' + required.table_name)
    JOIN sys.indexes primary_key
      ON primary_key.object_id = table_row.object_id AND primary_key.is_primary_key = 1
    JOIN sys.index_columns key_column
      ON key_column.object_id = primary_key.object_id AND key_column.index_id = primary_key.index_id
    JOIN sys.columns column_row
      ON column_row.object_id = key_column.object_id AND column_row.column_id = key_column.column_id
    JOIN sys.types type_row ON type_row.user_type_id = column_row.user_type_id
    WHERE column_row.name = N'id' AND type_row.name <> N'bigint'
)
    THROW 52813, 'A System Setup table primary key is not bigint.', 1;

DECLARE @required_pages TABLE
(
    module_code varchar(100) NOT NULL PRIMARY KEY,
    route_slug varchar(150) NOT NULL,
    parent_code varchar(100) NOT NULL
);

INSERT INTO @required_pages(module_code, route_slug, parent_code) VALUES
    ('MODULE_SETUP', 'module-setup', 'IT_SETUP'),
    ('USER_GROUP_SETUP', 'user-group-setup', 'IT_SETUP'),
    ('ACCESS_RIGHT_SETUP', 'access-right-setup', 'IT_SETUP'),
    ('USER_ACCESS_GROUP_SETUP', 'user-access-group-setup', 'IT_SETUP'),
    ('SYSTEM_PARAMETER_SETUP', 'system-parameter-setup', 'IT_SETUP'),
    ('COMPANY', 'company', 'HR_SETUP'),
    ('BRANCH_SITE', 'branch-site', 'HR_SETUP'),
    ('DEPARTMENT', 'department', 'HR_SETUP'),
    ('POSITION', 'position', 'HR_SETUP'),
    ('JOB_GRADE', 'job-grade', 'HR_SETUP'),
    ('HR_REFERENCE_DATA', 'hr-reference-data', 'HR_SETUP');

IF EXISTS
(
    SELECT 1
    FROM @required_pages required
    LEFT JOIN dbo.modules page_row
      ON page_row.module_code = required.module_code
     AND page_row.deleted_at IS NULL
    LEFT JOIN dbo.modules parent_row
      ON parent_row.id = page_row.parent_module_id
     AND parent_row.deleted_at IS NULL
    WHERE page_row.id IS NULL
       OR page_row.module_type <> 'PAGE'
       OR page_row.route_slug <> required.route_slug
       OR page_row.is_active = 0
       OR parent_row.module_code <> required.parent_code
       OR parent_row.module_type <> 'GROUP'
       OR parent_row.is_active = 0
)
    THROW 52801, 'A required System Setup page is missing, inactive, incorrectly routed, or under the wrong group.', 1;

IF EXISTS
(
    SELECT route_slug
    FROM dbo.modules
    WHERE route_slug IS NOT NULL AND deleted_at IS NULL
    GROUP BY route_slug
    HAVING COUNT(*) > 1
)
    THROW 52802, 'Duplicate active module route slugs exist.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE permission.can_view = 0
      AND (permission.can_create = 1 OR permission.can_edit = 1 OR permission.can_delete = 1
        OR permission.can_approve = 1 OR permission.can_export = 1 OR permission.can_view_sensitive = 1)
)
    THROW 52803, 'An action is granted without View permission.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE (permission.can_create = 1 AND module_row.supports_create = 0)
       OR (permission.can_edit = 1 AND module_row.supports_edit = 0)
       OR (permission.can_delete = 1 AND module_row.supports_delete = 0)
       OR (permission.can_approve = 1 AND module_row.supports_approve = 0)
       OR (permission.can_export = 1 AND module_row.supports_export = 0)
       OR (permission.can_view_sensitive = 1 AND module_row.is_sensitive = 0)
)
    THROW 52804, 'A saved access right exceeds the module capabilities.', 1;

IF EXISTS
(
    SELECT user_id
    FROM dbo.user_roles
    GROUP BY user_id
    HAVING SUM(CASE WHEN is_primary = 1 THEN 1 ELSE 0 END) > 1
)
    THROW 52805, 'A user has more than one primary user group.', 1;

IF COL_LENGTH(N'dbo.companies', N'registration_no') IS NULL
   OR COL_LENGTH(N'dbo.companies', N'company_type') IS NULL
   OR COL_LENGTH(N'dbo.companies', N'country') IS NULL
   OR COL_LENGTH(N'dbo.companies', N'state') IS NULL
   OR COL_LENGTH(N'dbo.companies', N'phone') IS NULL
   OR COL_LENGTH(N'dbo.companies', N'email') IS NULL
   OR COL_LENGTH(N'dbo.companies', N'website') IS NULL
    THROW 52806, 'Company master support columns are incomplete.', 1;

IF COL_LENGTH(N'dbo.branches', N'site_type') IS NULL
   OR COL_LENGTH(N'dbo.branches', N'city') IS NULL
   OR COL_LENGTH(N'dbo.branches', N'phone') IS NULL
   OR COL_LENGTH(N'dbo.branches', N'email') IS NULL
   OR COL_LENGTH(N'dbo.branches', N'site_manager_id') IS NULL
   OR COL_LENGTH(N'dbo.branches', N'effective_date') IS NULL
    THROW 52807, 'Branch / Site support columns are incomplete.', 1;

IF COL_LENGTH(N'dbo.departments', N'branch_id') IS NULL
   OR COL_LENGTH(N'dbo.departments', N'description') IS NULL
   OR COL_LENGTH(N'dbo.departments', N'effective_date') IS NULL
    THROW 52808, 'Department support columns are incomplete.', 1;

IF COL_LENGTH(N'dbo.positions', N'employment_category_id') IS NULL
   OR COL_LENGTH(N'dbo.positions', N'job_description') IS NULL
   OR COL_LENGTH(N'dbo.positions', N'minimum_headcount') IS NULL
    THROW 52809, 'Position support columns are incomplete.', 1;

IF COL_LENGTH(N'dbo.job_grades', N'description') IS NULL
   OR COL_LENGTH(N'dbo.reference_values', N'description') IS NULL
    THROW 52810, 'Job Grade or HR Reference Data support columns are incomplete.', 1;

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
    FROM @required_parameters required
    LEFT JOIN dbo.system_settings setting_row
      ON setting_row.setting_key = required.setting_key
     AND setting_row.company_id IS NULL
     AND setting_row.deleted_at IS NULL
    WHERE setting_row.id IS NULL
       OR setting_row.is_sensitive = 1
       OR ISJSON(setting_row.value_json) <> 1
       OR NULLIF(JSON_VALUE(setting_row.value_json, '$.name'), '') IS NULL
       OR NULLIF(JSON_VALUE(setting_row.value_json, '$.category'), '') IS NULL
       OR JSON_VALUE(setting_row.value_json, '$.value') IS NULL
       OR NULLIF(JSON_VALUE(setting_row.value_json, '$.dataType'), '') IS NULL
)
    THROW 52811, 'A required safe system parameter is missing or malformed.', 1;

IF EXISTS
(
    SELECT setting_key
    FROM dbo.system_settings
    WHERE setting_key LIKE 'parameter.%'
      AND company_id IS NULL
      AND deleted_at IS NULL
    GROUP BY setting_key
    HAVING COUNT(*) > 1
)
    THROW 52812, 'Duplicate global system parameters exist.', 1;

SELECT
    CAST(N'PASS' AS varchar(10)) AS verification,
    (SELECT COUNT(*) FROM @required_pages) AS implemented_system_setup_pages,
    (SELECT COUNT(*) FROM dbo.roles WHERE deleted_at IS NULL) AS user_group_count,
    (SELECT COUNT(*) FROM dbo.role_module_permissions) AS access_right_count,
    (SELECT COUNT(*) FROM dbo.system_settings
      WHERE setting_key LIKE 'parameter.%' AND company_id IS NULL AND deleted_at IS NULL) AS parameter_count,
    (SELECT COUNT(*) FROM dbo.audit_logs) AS audit_entry_count;

PRINT 'System Setup functional database verification passed.';
GO
