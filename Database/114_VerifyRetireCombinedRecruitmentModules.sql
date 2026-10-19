/*
    HQ HRMS - Verify Retirement of Combined Recruitment Modules
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS'
    THROW 55450, 'Run this verification against HRMS.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RETIRE_COMBINED_RECRUITMENT_MODULES_V1')
    THROW 55451, 'Version key RETIRE_COMBINED_RECRUITMENT_MODULES_V1 is missing.', 1;

-- Check that recruitment-management and recruitment-tools are archived
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug IN ('recruitment-management', 'recruitment-tools')
      AND (is_active <> 0 OR deleted_at IS NULL)
)
    THROW 55452, 'Legacy combined recruitment modules are still active or not archived.', 1;

-- Check that capabilities are revoked
IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions p
    JOIN dbo.modules m ON m.id = p.module_id
    WHERE m.route_slug IN ('recruitment-management', 'recruitment-tools')
      AND (
          p.can_view <> 0
          OR p.can_create <> 0
          OR p.can_edit <> 0
          OR p.can_delete <> 0
          OR p.can_approve <> 0
          OR p.can_export <> 0
          OR p.can_view_sensitive <> 0
      )
)
    THROW 55453, 'Legacy combined recruitment modules still hold active capabilities.', 1;

PRINT 'Verification SUCCESS: Combined recruitment modules are archived and capabilities revoked.';
