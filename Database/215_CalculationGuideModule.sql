/* Register the read-only guide as a standalone page under KPI & Appraisal. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

DECLARE @parentId bigint = (
    SELECT id FROM dbo.modules
    WHERE module_code = N'APPRAISAL' AND module_type = 'GROUP' AND deleted_at IS NULL
);

IF @parentId IS NOT NULL
    AND NOT EXISTS (
        SELECT 1 FROM dbo.modules WITH (UPDLOCK, HOLDLOCK)
        WHERE module_code = N'CALCULATION_GUIDE' OR route_slug = N'calculation-guide'
    )
BEGIN
    INSERT dbo.modules
        (parent_module_id, module_code, module_name, module_type, route_slug, description,
         data_scope, workspace_scope, sort_order, is_active, is_sensitive, is_system,
         supports_create, supports_edit, supports_delete, supports_approve, supports_export, created_at)
    VALUES
        (@parentId, N'CALCULATION_GUIDE', N'Calculation Guide', 'PAGE', N'calculation-guide',
         N'Read-only examples for appraisal scores, KPI rollups and 360° feedback.',
         'COMPANY', 'COMPANY', 5, 1, 0, 1, 0, 0, 0, 0, 0, SYSDATETIMEOFFSET());

    DECLARE @guideId bigint = (SELECT id FROM dbo.modules WHERE module_code = N'CALCULATION_GUIDE');

    -- The previous shortcut was available to groups that could open an appraisal page.
    -- Seed view rights once. Subsequent runs must respect administrators' changes.
    INSERT dbo.role_module_permissions
        (company_id, role_id, module_id, can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive)
    SELECT DISTINCT p.company_id, p.role_id, @guideId, 1, 0, 0, 0, 0, 0, 0
    FROM dbo.role_module_permissions p
    INNER JOIN dbo.modules m ON m.id = p.module_id
    WHERE p.company_id IS NOT NULL AND p.can_view = 1 AND m.is_active = 1 AND m.deleted_at IS NULL
      AND (
        m.route_slug IN ('appraisal-cycles', 'corporate-kpi', 'site-operational-kpi', 'staff-scorecard',
                         'my-scorecard', 'team-scorecards', 'my-appraisal', 'self-assessment', 'team-appraisals', 'review-subordinates')
        OR (m.route_slug = 'appraisal-360' AND m.data_scope = 'COMPANY' AND m.is_sensitive = 1 AND p.can_view_sensitive = 1)
      );
END;

COMMIT TRANSACTION;
