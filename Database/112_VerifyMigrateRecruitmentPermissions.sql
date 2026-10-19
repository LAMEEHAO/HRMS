/*
    HQ HRMS - Verify Permission Migration from Combined Recruitment to Stage Modules
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS'
    THROW 55430, 'Run this verification against HRMS.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'MIGRATE_RECRUITMENT_PERMISSIONS_V1')
    THROW 55431, 'Version key MIGRATE_RECRUITMENT_PERMISSIONS_V1 is missing.', 1;

DECLARE @mgmt_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'recruitment-management');
DECLARE @cand_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'recruitment-candidates');
DECLARE @offers_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'recruitment-offers');

IF @cand_id IS NULL OR @offers_id IS NULL
    THROW 55432, 'Stage modules are missing.', 1;

-- Check that roles with grants on recruitment-management have matching grants on candidates
IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions src
    JOIN dbo.roles r ON r.id = src.role_id
    WHERE src.module_id = @mgmt_id
      AND r.role_code <> 'SYSTEM_DEVELOPER'
      AND src.can_view = 1
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions dst
          WHERE dst.module_id = @cand_id
            AND dst.role_id = src.role_id
            AND (dst.company_id = src.company_id OR (dst.company_id IS NULL AND src.company_id IS NULL))
            AND dst.can_view = 1
      )
)
    THROW 55433, 'Some roles with recruitment-management view grant are missing candidates stage grant.', 1;

-- Check that named actions have been granted to at least one role
IF NOT EXISTS (SELECT 1 FROM dbo.role_module_action_permissions WHERE is_allowed = 1)
    THROW 55434, 'No named action permissions have been granted.', 1;

-- Security integrity check: verify offers.convert_to_employee was NOT granted to anyone lacking employee-list sensitive create
DECLARE @emp_list_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'employee-list');
IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_action_permissions p
    JOIN dbo.module_actions ma ON ma.id = p.module_action_id
    WHERE ma.action_code = 'offers.convert_to_employee'
      AND p.is_allowed = 1
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions emp
          WHERE emp.module_id = @emp_list_id
            AND emp.role_id = p.role_id
            AND (emp.company_id = p.company_id OR (emp.company_id IS NULL AND p.company_id IS NULL))
            AND emp.can_create = 1 AND emp.can_view_sensitive = 1
      )
)
    THROW 55435, 'Security integrity violation: offers.convert_to_employee granted without employee-list create and sensitive access.', 1;

PRINT 'Verification SUCCESS: Stage permissions migrated and named actions verified with security checks passed.';
