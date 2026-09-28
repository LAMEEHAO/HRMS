/* Safe, reusable System Parameter Setup data.
   This script deliberately reuses dbo.system_settings. It never imports
   appsettings, environment variables, user secrets, or sensitive rows. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
    THROW 52600, 'dbo.system_settings is missing. Run the baseline schema first.', 1;
IF OBJECT_ID(N'dbo.seq_system_settings', N'SO') IS NULL
    THROW 52601, 'dbo.seq_system_settings is missing. Run the baseline schema first.', 1;

DECLARE @max_id bigint = ISNULL((SELECT MAX(id) FROM dbo.system_settings), 0);
DECLARE @sequence_value bigint = (
    SELECT TRY_CONVERT(bigint, current_value)
    FROM sys.sequences
    WHERE object_id = OBJECT_ID(N'dbo.seq_system_settings'));
IF @sequence_value IS NULL OR @sequence_value <= @max_id
BEGIN
    DECLARE @restart_sql nvarchar(200) =
        N'ALTER SEQUENCE dbo.seq_system_settings RESTART WITH ' + CONVERT(nvarchar(30), @max_id + 1);
    EXEC sys.sp_executesql @restart_sql;
END;

DECLARE @now datetimeoffset = sysdatetimeoffset();
DECLARE @default_company nvarchar(30) = COALESCE(CONVERT(nvarchar(30), (
    SELECT TOP (1) id FROM dbo.companies WHERE deleted_at IS NULL AND is_active = 1 ORDER BY id)), N'');

DECLARE @safe_parameter TABLE
(
    setting_key varchar(150) NOT NULL PRIMARY KEY,
    value_json nvarchar(max) NOT NULL,
    description nvarchar(500) NOT NULL
);

INSERT INTO @safe_parameter(setting_key, value_json, description) VALUES
('parameter.system_name', N'{"name":"System Name","category":"General","value":"HQ HRMS","dataType":"Text","editable":true}', N'Name displayed for the HRMS platform.'),
('parameter.employee_id_prefix', N'{"name":"Employee ID Prefix","category":"Employee","value":"EMP","dataType":"Prefix","editable":true}', N'Prefix used when employee numbers are generated.'),
('parameter.default_country', N'{"name":"Default Country","category":"General","value":"Malaysia","dataType":"Country","editable":true}', N'Country preselected for new organisation and employee records.'),
('parameter.default_currency', N'{"name":"Default Currency","category":"Payroll","value":"MYR","dataType":"Currency","editable":true}', N'ISO currency code used for monetary values.'),
('parameter.date_format', N'{"name":"Date Format","category":"General","value":"dd MMM yyyy","dataType":"Date Format","editable":true}', N'Standard display format for dates across the HRMS.'),
('parameter.default_page_size', N'{"name":"Default Page Size","category":"General","value":"20","dataType":"Integer","editable":true}', N'Default number of records shown in a list.'),
('parameter.session_timeout', N'{"name":"Session Timeout","category":"Security","value":"480","dataType":"Minutes","editable":true}', N'Idle session duration in minutes before re-authentication is required.');

INSERT INTO @safe_parameter(setting_key, value_json, description)
VALUES
('parameter.default_company',
 CONCAT(N'{"name":"Default Company","category":"General","value":"', @default_company, N'","dataType":"Company","editable":true}'),
 N'Company selected by default in organisation-wide forms.'),
('parameter.default_leave_year',
 CONCAT(N'{"name":"Default Leave Year","category":"Leave","value":"', DATEPART(year, @now), N'","dataType":"Year","editable":true}'),
 N'Leave year selected by default for leave administration.');

INSERT INTO dbo.system_settings
    (id, company_id, setting_key, value_json, description, is_sensitive, is_active,
     created_at, updated_at, created_by, updated_by, deleted_at)
SELECT NEXT VALUE FOR dbo.seq_system_settings, NULL, source.setting_key, source.value_json,
       source.description, 0, 1, @now, NULL, NULL, NULL, NULL
FROM @safe_parameter source
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.system_settings target
    WHERE target.setting_key = source.setting_key
      AND target.company_id IS NULL
      AND target.deleted_at IS NULL
);

/* This page edits values only; definitions remain controlled and safe. */
UPDATE dbo.modules
SET supports_create = 0,
    supports_edit = 1,
    supports_delete = 0,
    updated_at = @now
WHERE module_code = 'SYSTEM_PARAMETER_SETUP' AND deleted_at IS NULL;

/* Clear capabilities the module no longer declares. Existing installations may
   still contain grants created when Module Setup advertised Create/Delete. */
UPDATE permission
SET can_create = 0,
    can_delete = 0,
    can_approve = 0
FROM dbo.role_module_permissions permission
JOIN dbo.modules module_row ON module_row.id = permission.module_id
WHERE module_row.module_code = 'SYSTEM_PARAMETER_SETUP';

/* The prompt grants HR Manager management of HR-related parameters. The page
   applies the category boundary; the module permission still honours future
   changes made in Access Right Setup. */
IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.hrms_setup_versions
    (
        version_key varchar(100) NOT NULL CONSTRAINT PK_hrms_setup_versions PRIMARY KEY,
        applied_at datetimeoffset NOT NULL CONSTRAINT DF_hrms_setup_versions_applied_at DEFAULT sysdatetimeoffset()
    );
END;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'SYSTEM_PARAMETER_SETUP_20260928_V1')
BEGIN
    UPDATE permission
    SET can_view = 1, can_edit = 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.roles role_row ON role_row.id = permission.role_id
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE role_row.role_code = 'HR_MANAGER'
      AND module_row.module_code = 'SYSTEM_PARAMETER_SETUP';

    IF @@ROWCOUNT = 0
    BEGIN
        INSERT INTO dbo.role_module_permissions
            (id, role_id, module_id, can_view, can_create, can_edit, can_delete,
             can_approve, can_export, can_view_sensitive)
        SELECT NEXT VALUE FOR dbo.seq_role_module_permissions, role_row.id, module_row.id,
               1, 0, 1, 0, 0, 0, 0
        FROM dbo.roles role_row
        CROSS JOIN dbo.modules module_row
        WHERE role_row.role_code = 'HR_MANAGER' AND role_row.deleted_at IS NULL
          AND module_row.module_code = 'SYSTEM_PARAMETER_SETUP' AND module_row.deleted_at IS NULL;
    END;

    INSERT INTO dbo.hrms_setup_versions(version_key) VALUES ('SYSTEM_PARAMETER_SETUP_20260928_V1');
END;

PRINT 'System Parameter Setup is ready.';
