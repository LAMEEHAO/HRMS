-- The upstream Accounting scripts grant business access to Super Admin and HR Manager.
-- Let the personal demo's System Developer inspect the Accounting pages.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (
    SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'PERSONAL_ACCOUNTING_ACCESS_V1'
)
BEGIN
    DECLARE @company_id bigint = (
        SELECT id FROM dbo.companies
        WHERE company_code = 'PERSONAL_DEMO' AND is_active = 1 AND deleted_at IS NULL
    );

    IF @company_id IS NOT NULL
    BEGIN
        INSERT dbo.role_module_permissions (
            company_id, role_id, module_id, can_view, can_create,
            can_edit, can_delete, can_approve, can_export, can_view_sensitive
        )
        SELECT @company_id, r.id, m.id, 1, 0, 0, 0, 0, 0, 0
        FROM dbo.roles r
        CROSS JOIN dbo.modules m
        WHERE r.role_code = 'SYSTEM_DEVELOPER' AND r.is_active = 1 AND r.deleted_at IS NULL
          AND (m.module_code = 'ACCOUNTING' OR m.module_code LIKE 'ACC[_]%')
          AND m.is_active = 1 AND m.deleted_at IS NULL
          AND NOT EXISTS (
              SELECT 1 FROM dbo.role_module_permissions p
              WHERE p.company_id = @company_id AND p.role_id = r.id AND p.module_id = m.id
          );

        INSERT dbo.hrms_setup_versions (version_key) VALUES ('PERSONAL_ACCOUNTING_ACCESS_V1');
    END;
END;

COMMIT TRANSACTION;
