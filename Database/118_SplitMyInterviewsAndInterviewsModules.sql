/*
    HQ HRMS - Split My Interviews and Interviews Modules (118)

    1. Activates MY_INTERVIEWS as an independent module under RECRUITMENT group:
       - Positioned at sort_order = 2 (directly below Overview at 1).
       - Supports View and Edit (for interviewers to declare availability and submit their own scorecards).
       - Does NOT support Create, Delete, Approve, Export, or Sensitive.
       - Workspace scope = COMPANY, Data scope = SELF.
    2. Re-orders stage modules under RECRUITMENT group:
       - RECRUITMENT_OVERVIEW = 1
       - MY_INTERVIEWS = 2
       - RECRUITMENT_REQUISITIONS = 3
       - RECRUITMENT_VACANCIES = 4
       - RECRUITMENT_CANDIDATES = 5
       - RECRUITMENT_INTERVIEWS = 6
       - RECRUITMENT_OFFERS = 7
       - RECRUITMENT_ONBOARDING = 8
       - RECRUITMENT_SETUP = 9
    3. Seeds permissions for MY_INTERVIEWS in dbo.role_module_permissions:
       - Grants View and Edit to EMPLOYEE, MANAGER_SUPERVISOR, HR_MANAGER, SUPER_ADMIN.
    4. Enforces RECRUITMENT_INTERVIEWS permissions:
       - Retains full rights (View, Create, Edit, Delete, Approve, Export, Sensitive) for HR_MANAGER and SUPER_ADMIN.
       - Revokes from EMPLOYEE (regular interviewers use My Interviews).
    5. Updates dbo.hrms_setup_versions with 'SPLIT_MY_INTERVIEWS_AND_INTERVIEWS_MODULES_V1'.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55470, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @group_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT'
      AND module_type = 'GROUP'
      AND deleted_at IS NULL
);

IF @group_id IS NULL
    THROW 55471, 'Recruitment group module was not found.', 1;

-- 1. Insert or update MY_INTERVIEWS module
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'MY_INTERVIEWS')
BEGIN
    INSERT dbo.modules
    (
        module_code, module_name, parent_module_id, description, sort_order,
        is_active, created_at, module_type, route_slug,
        supports_create, supports_edit, supports_delete, supports_approve,
        supports_export, is_sensitive, is_system, workspace_scope, data_scope
    )
    VALUES
    (
        'MY_INTERVIEWS', N'My Interviews', @group_id,
        N'Personal interview schedules, interviewer availability slots, and assigned scorecards.',
        2, 1, @now, 'PAGE', 'my-interviews',
        0, 1, 0, 0,
        0, 0, 0, 'COMPANY', 'SELF'
    );
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET module_name = N'My Interviews',
        parent_module_id = @group_id,
        description = N'Personal interview schedules, interviewer availability slots, and assigned scorecards.',
        sort_order = 2,
        is_active = 1,
        module_type = 'PAGE',
        route_slug = 'my-interviews',
        supports_create = 0,
        supports_edit = 1,
        supports_delete = 0,
        supports_approve = 0,
        supports_export = 0,
        is_sensitive = 0,
        workspace_scope = 'COMPANY',
        data_scope = 'SELF',
        deleted_at = NULL,
        updated_at = @now
    WHERE module_code = 'MY_INTERVIEWS';
END;

DECLARE @my_int_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'MY_INTERVIEWS');
DECLARE @int_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_INTERVIEWS');

-- 2. Update sort orders for modules under RECRUITMENT group
UPDATE dbo.modules SET sort_order = 1 WHERE module_code = 'RECRUITMENT_OVERVIEW';
UPDATE dbo.modules SET sort_order = 2 WHERE module_code = 'MY_INTERVIEWS';
UPDATE dbo.modules SET sort_order = 3 WHERE module_code = 'RECRUITMENT_REQUISITIONS';
UPDATE dbo.modules SET sort_order = 4 WHERE module_code = 'RECRUITMENT_VACANCIES';
UPDATE dbo.modules SET sort_order = 5 WHERE module_code = 'RECRUITMENT_CANDIDATES';
UPDATE dbo.modules SET sort_order = 6 WHERE module_code = 'RECRUITMENT_INTERVIEWS';
UPDATE dbo.modules SET sort_order = 7 WHERE module_code = 'RECRUITMENT_OFFERS';
UPDATE dbo.modules SET sort_order = 8 WHERE module_code = 'RECRUITMENT_ONBOARDING';
UPDATE dbo.modules SET sort_order = 9 WHERE module_code = 'RECRUITMENT_SETUP';

-- 3. Update existing or insert permissions for MY_INTERVIEWS
-- Existing permissions for MY_INTERVIEWS: update to can_view = 1, can_edit = 1, can_approve = 0
UPDATE p
SET can_view = 1,
    can_edit = 1,
    can_create = 0,
    can_delete = 0,
    can_approve = 0,
    can_export = 0,
    can_view_sensitive = 0
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
WHERE p.module_id = @my_int_id
  AND r.role_code IN ('EMPLOYEE', 'MANAGER_SUPERVISOR', 'HR_MANAGER', 'SUPER_ADMIN', 'SYSTEM_DEVELOPER');

-- Insert missing company-specific grants for MY_INTERVIEWS
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    c.id,
    r.id,
    @my_int_id,
    1, 0, 1, 0, 0, 0, 0
FROM dbo.companies c
CROSS JOIN dbo.roles r
WHERE c.deleted_at IS NULL
  AND r.role_code IN ('EMPLOYEE', 'MANAGER_SUPERVISOR', 'HR_MANAGER', 'SUPER_ADMIN')
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @my_int_id
        AND existing.role_id = r.id
        AND existing.company_id = c.id
  );

-- Insert missing company-agnostic (NULL company_id) grants if role uses them
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    NULL,
    r.id,
    @my_int_id,
    1, 0, 1, 0, 0, 0, 0
FROM dbo.roles r
WHERE r.role_code IN ('EMPLOYEE', 'MANAGER_SUPERVISOR', 'HR_MANAGER', 'SUPER_ADMIN')
  AND EXISTS (SELECT 1 FROM dbo.role_module_permissions p WHERE p.role_id = r.id AND p.company_id IS NULL)
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @my_int_id
        AND existing.role_id = r.id
        AND existing.company_id IS NULL
  );

-- 4. Separate RECRUITMENT_INTERVIEWS from EMPLOYEE:
-- Revoke RECRUITMENT_INTERVIEWS grants from regular EMPLOYEE role
UPDATE p
SET can_view = 0,
    can_create = 0,
    can_edit = 0,
    can_delete = 0,
    can_approve = 0,
    can_export = 0,
    can_view_sensitive = 0
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
WHERE p.module_id = @int_id
  AND r.role_code = 'EMPLOYEE';

-- Ensure HR_MANAGER and SUPER_ADMIN have full approval and view on RECRUITMENT_INTERVIEWS
UPDATE p
SET can_view = 1,
    can_create = 1,
    can_edit = 1,
    can_delete = 1,
    can_approve = 1,
    can_export = 1,
    can_view_sensitive = 1
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
WHERE p.module_id = @int_id
  AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN');

-- 5. Record Setup Version
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'SPLIT_MY_INTERVIEWS_AND_INTERVIEWS_MODULES_V1')
BEGIN
    INSERT dbo.hrms_setup_versions (version_key, applied_at)
    VALUES ('SPLIT_MY_INTERVIEWS_AND_INTERVIEWS_MODULES_V1', @now);
END;

COMMIT TRANSACTION;
