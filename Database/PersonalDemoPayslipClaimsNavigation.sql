/* Supply the legacy Payslip & Claims registrations expected by upstream 229.
   Preserve existing module identities, grants and explicit denials. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

DECLARE @company bigint = (
    SELECT id FROM dbo.companies WHERE company_code = 'PERSONAL_DEMO' AND deleted_at IS NULL
);
IF @company IS NULL
    THROW 56930, 'The personal demo company is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'PAYSLIP')
    INSERT dbo.modules (
        module_code, module_name, module_type, icon_key, sort_order, is_active,
        is_sensitive, is_system, supports_create, supports_edit, supports_delete,
        supports_approve, supports_export, workspace_scope, data_scope, created_at
    )
    VALUES ('PAYSLIP', N'Payslip & Claims', 'GROUP', 'receipt', 10, 1,
        0, 1, 0, 0, 0, 0, 0, 'COMPANY', 'COMPANY', SYSDATETIMEOFFSET());

DECLARE @payslip bigint = (
    SELECT id FROM dbo.modules WHERE module_code = 'PAYSLIP' AND module_type = 'GROUP'
        AND is_active = 1 AND deleted_at IS NULL AND parent_module_id IS NULL
);
DECLARE @time bigint = (
    SELECT id FROM dbo.modules WHERE module_code = 'SPACE_TIME_PAY' AND module_type = 'GROUP'
        AND is_active = 1 AND deleted_at IS NULL
);
IF @payslip IS NULL OR @time IS NULL
    THROW 56931, 'A required Payslip & Claims navigation group is missing.', 1;

INSERT dbo.modules (
    module_code, module_name, route_slug, parent_module_id, module_type, sort_order,
    is_active, is_sensitive, is_system, supports_create, supports_edit, supports_delete,
    supports_approve, supports_export, workspace_scope, data_scope, created_at
)
SELECT p.code, p.label, p.slug, p.parent_id, 'PAGE', p.position,
    1, p.sensitive, 1, 0, 0, 0, 0, 0, 'COMPANY', p.data_scope, SYSDATETIMEOFFSET()
FROM (VALUES
    ('PAYSLIP_CLAIMS_AUDIT_TRAIL', N'Audit Trail', 'payslip-claims-audit-trail', @payslip, 20, 1, 'COMPANY'),
    ('ALLOWANCE_DEDUCTION', N'My Pay Adjustments', 'allowance-deductions', @time, 40, 0, 'SELF')
) p(code, label, slug, parent_id, position, sensitive, data_scope)
WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = p.code OR m.route_slug = p.slug);

UPDATE dbo.modules
SET parent_module_id = @payslip, sort_order = 10, updated_at = SYSDATETIMEOFFSET()
WHERE route_slug = 'payslips' AND deleted_at IS NULL
  AND (ISNULL(parent_module_id, 0) <> @payslip OR sort_order <> 10);

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'PERSONAL_PAYSLIP_CLAIMS_NAV_V1')
BEGIN
    INSERT dbo.role_module_permissions (
        company_id, role_id, module_id, can_view, can_create,
        can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT @company, r.id, m.id, 1, grant_row.can_create, 0, 0, grant_row.can_approve, 0, 0
    FROM (VALUES
        ('EMPLOYEE', 'my-claims', 1, 0),
        ('EMPLOYEE', 'overtime-claim', 1, 0),
        ('EMPLOYEE', 'allowance-deductions', 0, 0),
        ('SYSTEM_DEVELOPER', 'allowance-deductions', 0, 0),
        ('SYSTEM_DEVELOPER', 'payslip-claims-audit-trail', 0, 0),
        ('SUPER_ADMIN', 'claim-approval', 0, 1),
        ('HR_MANAGER', 'claim-approval', 0, 1)
    ) grant_row(role_code, slug, can_create, can_approve)
    JOIN dbo.roles r ON r.role_code = grant_row.role_code AND r.is_active = 1 AND r.deleted_at IS NULL
    JOIN dbo.modules m ON m.route_slug = grant_row.slug AND m.is_active = 1 AND m.deleted_at IS NULL
    WHERE NOT EXISTS (
        SELECT 1 FROM dbo.role_module_permissions p
        WHERE p.company_id = @company AND p.role_id = r.id AND p.module_id = m.id
    );

    INSERT dbo.hrms_setup_versions (version_key) VALUES ('PERSONAL_PAYSLIP_CLAIMS_NAV_V1');
END;

COMMIT TRANSACTION;
