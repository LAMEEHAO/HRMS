/* Sidebar and Module Setup share this module hierarchy. Only navigation metadata is changed. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56900, 'Unexpected database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @leave bigint = (SELECT id FROM dbo.modules WITH (UPDLOCK, HOLDLOCK)
        WHERE module_code = 'LEAVE' AND module_type = 'GROUP' AND deleted_at IS NULL);
    IF @leave IS NULL THROW 56901, 'The e-Leave module is missing.', 1;

    IF EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEAVE_SETTINGS'
        AND (module_type <> 'GROUP' OR ISNULL(parent_module_id, 0) <> @leave
            OR route_slug IS NOT NULL OR deleted_at IS NOT NULL))
        THROW 56902, 'The leave settings module code is already in use.', 1;

    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEAVE_SETTINGS')
        INSERT dbo.modules (parent_module_id, module_code, module_name, module_type, data_scope, workspace_scope,
            sort_order, is_active, is_sensitive, is_system, supports_create, supports_edit, supports_delete,
            supports_approve, supports_export, created_at)
        VALUES (@leave, 'LEAVE_SETTINGS', N'Settings', 'GROUP', 'COMPANY', 'COMPANY',
            100, 1, 0, 1, 0, 0, 0, 0, 0, SYSDATETIMEOFFSET());

    DECLARE @settings bigint = (SELECT id FROM dbo.modules WHERE module_code = 'LEAVE_SETTINGS');
    DECLARE @pages TABLE (slug varchar(100) PRIMARY KEY, label nvarchar(200), parent_id bigint, position int);
    INSERT @pages VALUES
        ('leave-approval', N'Leave Approvals', @leave, 10),
        ('leave-records', N'Leave Records', @leave, 20),
        ('company-calendar', N'Company Calendar', @leave, 30),
        ('leave-setup', N'Leave Types', @settings, 10),
        ('fiscal-year-setup', N'Leave Year', @settings, 20),
        ('leave-approval-setup', N'Approval Flows', @settings, 30),
        ('department-shifts', N'Shifts & Holidays', @settings, 40),
        ('leave-setup-audit', N'Audit Trail', @settings, 50);

    UPDATE m
    SET parent_module_id = p.parent_id, module_name = p.label, sort_order = p.position,
        updated_at = SYSDATETIMEOFFSET()
    FROM dbo.modules m JOIN @pages p ON p.slug = m.route_slug
    WHERE m.module_type = 'PAGE' AND m.deleted_at IS NULL
        AND (ISNULL(m.parent_module_id, 0) <> p.parent_id
            OR m.module_name <> p.label OR m.sort_order <> p.position);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
