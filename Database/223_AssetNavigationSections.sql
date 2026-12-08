/* Shared sidebar and Module Setup hierarchy. Existing page IDs, routes and grants are retained. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56900, 'Unexpected database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @parent bigint = (SELECT id FROM dbo.modules WITH (UPDLOCK, HOLDLOCK)
        WHERE module_code = 'ASSET_MANAGEMENT' AND module_type = 'GROUP' AND deleted_at IS NULL);
    IF @parent IS NULL THROW 56901, 'Asset Management module is missing.', 1;

    DECLARE @sections TABLE (code varchar(100) PRIMARY KEY, label nvarchar(200), sort_order int);
    INSERT @sections VALUES
        ('ASSET_OPERATIONS', N'Asset operations', 20),
        ('ASSET_OFFBOARDING_AUDIT', N'Offboarding & audit', 30);

    IF EXISTS (
        SELECT 1 FROM dbo.modules m JOIN @sections s ON s.code = m.module_code
        WHERE m.module_type <> 'GROUP' OR ISNULL(m.parent_module_id, 0) <> @parent
            OR m.route_slug IS NOT NULL OR m.deleted_at IS NOT NULL
    ) THROW 56902, 'An Asset Management section code is already in use.', 1;

    INSERT dbo.modules (parent_module_id, module_code, module_name, module_type, data_scope, workspace_scope,
        sort_order, is_active, is_sensitive, is_system, supports_create, supports_edit, supports_delete,
        supports_approve, supports_export, created_at)
    SELECT @parent, s.code, s.label, 'GROUP', 'COMPANY', 'COMPANY', s.sort_order,
        1, 0, 1, 0, 0, 0, 0, 0, SYSDATETIMEOFFSET()
    FROM @sections s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = s.code);

    DECLARE @pages TABLE (code varchar(100) PRIMARY KEY, section varchar(100), label nvarchar(200), sort_order int);
    INSERT @pages VALUES
        ('ASSET_DASHBOARD', NULL, N'Overview', 10),
        ('ASSET_INVENTORY', 'ASSET_OPERATIONS', N'Asset register', 10),
        ('ASSET_ASSIGNMENTS', 'ASSET_OPERATIONS', NULL, 20),
        ('ASSET_MAINTENANCE', 'ASSET_OPERATIONS', NULL, 30),
        ('ASSET_EXIT_CLEARANCE', 'ASSET_OFFBOARDING_AUDIT', NULL, 10),
        ('ASSET_AUDIT_TRAIL', 'ASSET_OFFBOARDING_AUDIT', NULL, 20),
        ('ASSET_SETUP', NULL, N'Settings', 15);

    UPDATE m
    SET parent_module_id = COALESCE(s.id, @parent),
        module_name = COALESCE(p.label, m.module_name),
        sort_order = p.sort_order,
        updated_at = SYSDATETIMEOFFSET()
    FROM dbo.modules m JOIN @pages p ON p.code = m.module_code
    LEFT JOIN dbo.modules s ON s.module_code = p.section
    WHERE m.module_type = 'PAGE' AND m.deleted_at IS NULL
      -- Preserve Settings and its neighbors after an administrator moves it.
      AND NOT (p.code = 'ASSET_SETUP' AND ISNULL(m.parent_module_id, 0) <> @parent)
      AND NOT (p.section = 'ASSET_OFFBOARDING_AUDIT' AND m.parent_module_id = s.id
          AND EXISTS (SELECT 1 FROM dbo.modules settings
              WHERE settings.module_code = 'ASSET_SETUP' AND settings.parent_module_id = s.id
                AND settings.deleted_at IS NULL))
      AND (ISNULL(m.parent_module_id, 0) <> COALESCE(s.id, @parent)
           OR m.module_name <> COALESCE(p.label, m.module_name) OR m.sort_order <> p.sort_order);
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
