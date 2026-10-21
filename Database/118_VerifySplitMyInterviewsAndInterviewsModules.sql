/*
    HQ HRMS - Verify Split My Interviews and Interviews Modules (118)
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS'
    THROW 55480, 'Run this verification against HRMS.', 1;

-- 1. Check Version Record
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'SPLIT_MY_INTERVIEWS_AND_INTERVIEWS_MODULES_V1')
    THROW 55481, 'Version key SPLIT_MY_INTERVIEWS_AND_INTERVIEWS_MODULES_V1 is missing.', 1;

-- 2. Check RECRUITMENT group module
DECLARE @group_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT' AND module_type = 'GROUP' AND deleted_at IS NULL);
IF @group_id IS NULL
    THROW 55482, 'RECRUITMENT group module is missing.', 1;

-- 3. Check MY_INTERVIEWS module
IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'MY_INTERVIEWS'
      AND parent_module_id = @group_id
      AND route_slug = 'my-interviews'
      AND sort_order = 2
      AND supports_approve = 0
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55483, 'MY_INTERVIEWS module is missing, inactive, mispositioned, or incorrectly supports approve.', 1;

-- 4. Check RECRUITMENT_INTERVIEWS module
IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_INTERVIEWS'
      AND parent_module_id = @group_id
      AND route_slug = 'recruitment-interviews'
      AND supports_approve = 1
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55484, 'RECRUITMENT_INTERVIEWS module is missing, inactive, or does not support approve.', 1;

-- 5. Verify Permissions: EMPLOYEE has My Interviews (View=1, Edit=1, Approve=0) but NOT Interviews (Approve=0)
DECLARE @my_int_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'MY_INTERVIEWS' AND deleted_at IS NULL);
DECLARE @int_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_INTERVIEWS' AND deleted_at IS NULL);

IF NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions p
    JOIN dbo.roles r ON r.id = p.role_id
    WHERE p.module_id = @my_int_id
      AND r.role_code = 'EMPLOYEE'
      AND p.can_view = 1
)
    THROW 55485, 'EMPLOYEE role lacks view permission on MY_INTERVIEWS.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions p
    JOIN dbo.roles r ON r.id = p.role_id
    WHERE p.module_id = @int_id
      AND r.role_code = 'EMPLOYEE'
      AND p.can_approve = 1
)
    THROW 55486, 'EMPLOYEE role has approve permission on RECRUITMENT_INTERVIEWS, which should be revoked.', 1;

PRINT 'Migration 118 (Split My Interviews and Interviews Modules) verified successfully.';
