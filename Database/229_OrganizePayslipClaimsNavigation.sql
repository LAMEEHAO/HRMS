/* Navigation metadata only. The inbox keeps its existing claim-approval module. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56900, 'Unexpected database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @payslip bigint = (SELECT id FROM dbo.modules WITH (UPDLOCK, HOLDLOCK)
        WHERE module_code = 'PAYSLIP' AND module_type = 'GROUP' AND deleted_at IS NULL);
    DECLARE @time bigint = (SELECT id FROM dbo.modules
        WHERE module_code = 'SPACE_TIME_PAY' AND module_type = 'GROUP' AND deleted_at IS NULL);
    IF @payslip IS NULL OR @time IS NULL
        THROW 56901, 'A required navigation group is missing.', 1;

    DECLARE @sections TABLE (code varchar(100) PRIMARY KEY, label nvarchar(200), parent_id bigint, position int);
    INSERT @sections VALUES
        ('PAYSLIP_SETTINGS', N'Settings', @payslip, 100);

    IF EXISTS (SELECT 1 FROM dbo.modules m JOIN @sections s ON s.code = m.module_code
        WHERE m.module_type <> 'GROUP' OR ISNULL(m.parent_module_id, 0) <> s.parent_id
            OR m.route_slug IS NOT NULL OR m.deleted_at IS NOT NULL)
        THROW 56902, 'A navigation section code is already in use.', 1;

    INSERT dbo.modules (parent_module_id, module_code, module_name, module_type, data_scope, workspace_scope,
        sort_order, is_active, is_sensitive, is_system, supports_create, supports_edit, supports_delete,
        supports_approve, supports_export, created_at)
    SELECT s.parent_id, s.code, s.label, 'GROUP', 'COMPANY', 'COMPANY',
        s.position, 1, 0, 1, 0, 0, 0, 0, 0, SYSDATETIMEOFFSET()
    FROM @sections s
    WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = s.code);

    DECLARE @settings bigint = (SELECT id FROM dbo.modules WHERE module_code = 'PAYSLIP_SETTINGS');
    DECLARE @pages TABLE (slug varchar(100) PRIMARY KEY, label nvarchar(200), parent_id bigint, position int);
    INSERT @pages VALUES
        ('claim-approval', N'Claim & OT Approvals', @payslip, 5),
        ('my-claims', N'My Claims', @time, 20),
        ('overtime-claim', N'My Overtime Claims', @time, 25),
        ('my-payslip', N'My Payslip', @time, 30),
        ('my-payroll', N'Payroll Review', @time, 35),
        ('allowance-deductions', N'My Pay Adjustments', @time, 40),
        ('payroll-approval-setup', N'Approval Flows', @settings, 10),
        ('payslip-claims-audit-trail', N'Audit Trail', @settings, 20);

    UPDATE m
    SET parent_module_id = p.parent_id, module_name = p.label, sort_order = p.position,
        updated_at = SYSDATETIMEOFFSET()
    FROM dbo.modules m JOIN @pages p ON p.slug = m.route_slug
    WHERE m.module_type = 'PAGE' AND m.deleted_at IS NULL
        AND (ISNULL(m.parent_module_id, 0) <> p.parent_id
            OR m.module_name <> p.label OR m.sort_order <> p.position);

    -- Retire the previous group only if no pages or subgroups still use it.
    UPDATE section SET is_active = 0, updated_at = SYSDATETIMEOFFSET()
    FROM dbo.modules section JOIN dbo.modules parent ON parent.id = section.parent_module_id
    WHERE section.module_code = 'TEAM_APPROVALS' AND parent.module_code = 'MY_TEAM'
      AND section.module_type = 'GROUP' AND section.is_active = 1 AND section.deleted_at IS NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.modules child
          WHERE child.parent_module_id = section.id AND child.deleted_at IS NULL);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
