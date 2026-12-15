-- =====================================================================
-- 120_SplitApprovalSetupPages.sql
-- Splits Approval Setup into two pages, each its own module so access can be granted separately:
--   * Leave Approval Setup    (leave-approval-setup)    - under Leave
--   * Payroll Approval Setup  (payroll-approval-setup)  - under Payroll (claims, overtime, bonus)
-- Whoever could use the old combined "Approval Setup" module (109_MultilevalApproval.sql) gets the
-- same rights on both new ones. A separate Claims Approval Setup module, if an earlier version of
-- this script created it, is switched off. The old module is switched off in the menu; its page still
-- works by direct link. Idempotent: safe to run more than once. Never deletes data.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.modules', N'U') IS NOT NULL
BEGIN
    DECLARE @payroll bigint = COALESCE(
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'PAYROLL' AND deleted_at IS NULL),
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'LEAVE' AND deleted_at IS NULL),
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'DASHBOARD' AND deleted_at IS NULL));
    DECLARE @leave bigint = COALESCE(
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'LEAVE' AND deleted_at IS NULL),
        @payroll);

    DECLARE @defs TABLE (code nvarchar(60), name nvarchar(100), slug nvarchar(60), parent bigint);
    INSERT @defs VALUES
        ('LEAVE_APPROVAL_SETUP',   N'Leave Approval Setup',   'leave-approval-setup',   @leave),
        ('PAYROLL_APPROVAL_SETUP', N'Approval Flows',          'payroll-approval-setup', @payroll);

    INSERT dbo.modules(module_code, module_name, parent_module_id, sort_order, is_active, created_at,
                       module_type, route_slug, supports_create, supports_edit, supports_delete,
                       supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope)
    SELECT d.code, d.name, d.parent,
           COALESCE((SELECT MAX(sort_order) FROM dbo.modules m WHERE m.parent_module_id = d.parent), 0) + 1,
           1, SYSDATETIMEOFFSET(), 'PAGE', d.slug, 1, 1, 1, 0, 0, 0, 1, 'COMPANY', 'COMPANY'
    FROM @defs d
    WHERE d.parent IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = d.code);

    IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NOT NULL
    BEGIN
        DECLARE @old bigint = (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'APPROVAL_SETUP' AND deleted_at IS NULL);

        -- Same rights as the old combined module.
        IF @old IS NOT NULL
            INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                               can_delete, can_approve, can_export, can_view_sensitive)
            SELECT p.company_id, p.role_id, m.id, p.can_view, p.can_create, p.can_edit,
                   p.can_delete, p.can_approve, p.can_export, p.can_view_sensitive
            FROM dbo.role_module_permissions p
            JOIN dbo.modules m ON m.module_code IN ('LEAVE_APPROVAL_SETUP','PAYROLL_APPROVAL_SETUP')
            WHERE p.module_id = @old
              AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions x
                              WHERE x.role_id = p.role_id AND x.module_id = m.id
                                AND (x.company_id = p.company_id OR (x.company_id IS NULL AND p.company_id IS NULL)));

        -- Default audience if the old module had no grants (same as Leave Setup).
        DECLARE @scopes TABLE (company_id bigint NULL);
        INSERT @scopes VALUES (NULL);
        INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;
        INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                           can_delete, can_approve, can_export, can_view_sensitive)
        SELECT s.company_id, r.id, m.id, 1, 1, 1, 1, 0, 0, 0
        FROM @scopes s
        CROSS JOIN dbo.roles r
        JOIN dbo.modules m ON m.module_code IN ('LEAVE_APPROVAL_SETUP','PAYROLL_APPROVAL_SETUP')
        WHERE r.deleted_at IS NULL AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
          AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions x
                          WHERE x.role_id = r.id AND x.module_id = m.id
                            AND (x.company_id = s.company_id OR (x.company_id IS NULL AND s.company_id IS NULL)));
    END;

    -- Claims are now managed on the Payroll page: retire the separate Claims module if it exists.
    UPDATE dbo.modules SET is_active = 0 WHERE module_code = 'CLAIMS_APPROVAL_SETUP' AND is_active = 1;

    -- Hide the combined page from the menu (rows and grants are kept).
    UPDATE dbo.modules SET is_active = 0
    WHERE module_code = 'APPROVAL_SETUP' AND is_active = 1
      AND EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEAVE_APPROVAL_SETUP');
END;
GO
