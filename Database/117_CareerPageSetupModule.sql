/*
    HQ HRMS - Career Page Setup Child Module and Permissions Migration (117)

    1. Creates child setup module CAREER_PAGE_SETUP under RECRUITMENT_SETUP with route 'career-page-setup'.
    2. Ensures module actions vacancies.publish_posting and vacancies.close exist under RECRUITMENT_VACANCIES.
    3. Grants default permissions for CAREER_PAGE_SETUP to HR_MANAGER and SUPER_ADMIN roles for existing companies.
    4. Grants default action permissions for vacancies.publish_posting and vacancies.close to HR_MANAGER and SUPER_ADMIN roles.
    5. Updates dbo.hrms_setup_versions with 'CAREER_PAGE_SETUP_MODULE_V1'.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55450, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @setup_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_SETUP'
      AND deleted_at IS NULL
);

IF @setup_id IS NULL
    THROW 55451, 'Recruitment Setup module could not be resolved.', 1;

-- 1. Insert or update child setup module CAREER_PAGE_SETUP under RECRUITMENT_SETUP
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'CAREER_PAGE_SETUP')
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
        'CAREER_PAGE_SETUP', N'Career Page Settings', @setup_id,
        N'Public career portal settings including company slug, headline, theme accent colour, and contact email.',
        8, 1, @now, 'PAGE', 'career-page-setup',
        0, 1, 0, 0,
        0, 1, 0, 'COMPANY', 'COMPANY'
    );
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET module_name = N'Career Page Settings',
        parent_module_id = @setup_id,
        description = N'Public career portal settings including company slug, headline, theme accent colour, and contact email.',
        sort_order = 8,
        is_active = 1,
        module_type = 'PAGE',
        route_slug = 'career-page-setup',
        supports_create = 0,
        supports_edit = 1,
        supports_delete = 0,
        supports_approve = 0,
        supports_export = 0,
        is_sensitive = 1,
        is_system = 0,
        workspace_scope = 'COMPANY',
        data_scope = 'COMPANY',
        deleted_at = NULL,
        updated_at = @now
    WHERE module_code = 'CAREER_PAGE_SETUP';
END;

DECLARE @career_setup_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'CAREER_PAGE_SETUP');

-- 2. Ensure module actions exist under RECRUITMENT_VACANCIES
DECLARE @m_vacancies bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_VACANCIES' AND deleted_at IS NULL);
IF @m_vacancies IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.module_actions WHERE module_id = @m_vacancies AND action_code = 'vacancies.publish_posting' AND deleted_at IS NULL)
    BEGIN
        INSERT dbo.module_actions (module_id, action_code, label, description, sort_order, is_active, created_at)
        VALUES (@m_vacancies, 'vacancies.publish_posting', N'Publish Job Posting', N'Publish or unpublish public job postings.', 1, 1, @now);
    END;

    IF NOT EXISTS (SELECT 1 FROM dbo.module_actions WHERE module_id = @m_vacancies AND action_code = 'vacancies.close' AND deleted_at IS NULL)
    BEGIN
        INSERT dbo.module_actions (module_id, action_code, label, description, sort_order, is_active, created_at)
        VALUES (@m_vacancies, 'vacancies.close', N'Close Vacancy', N'Close active job vacancies.', 2, 1, @now);
    END;
END;

-- 3. Grant default module permissions for CAREER_PAGE_SETUP to HR_MANAGER and SUPER_ADMIN for all active companies
-- (never SYSTEM_DEVELOPER; never overwrite existing grants)
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    c.id,
    r.id,
    @career_setup_id,
    1, 0, 1, 0, 0, 0, 1
FROM dbo.companies c
CROSS JOIN dbo.roles r
WHERE c.deleted_at IS NULL
  AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @career_setup_id
        AND existing.role_id = r.id
        AND (existing.company_id = c.id OR (existing.company_id IS NULL AND c.id IS NULL))
  );

-- Also ensure company-agnostic (NULL company_id) grants if role uses them
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    NULL,
    r.id,
    @career_setup_id,
    1, 0, 1, 0, 0, 0, 1
FROM dbo.roles r
WHERE r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
  AND EXISTS (SELECT 1 FROM dbo.role_module_permissions p WHERE p.role_id = r.id AND p.company_id IS NULL)
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @career_setup_id
        AND existing.role_id = r.id
        AND existing.company_id IS NULL
  );

-- 4. Grant action permissions for vacancies.publish_posting and vacancies.close to HR_MANAGER and SUPER_ADMIN
DECLARE @act_publish bigint = (SELECT id FROM dbo.module_actions WHERE action_code = 'vacancies.publish_posting' AND deleted_at IS NULL);
DECLARE @act_close bigint = (SELECT id FROM dbo.module_actions WHERE action_code = 'vacancies.close' AND deleted_at IS NULL);

IF @act_publish IS NOT NULL
BEGIN
    INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
    SELECT DISTINCT c.id, r.id, @act_publish, 1, @now
    FROM dbo.companies c
    CROSS JOIN dbo.roles r
    WHERE c.deleted_at IS NULL
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_action_permissions existing
          WHERE existing.module_action_id = @act_publish
            AND existing.role_id = r.id
            AND existing.company_id = c.id
      );
END;

IF @act_close IS NOT NULL
BEGIN
    INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
    SELECT DISTINCT c.id, r.id, @act_close, 1, @now
    FROM dbo.companies c
    CROSS JOIN dbo.roles r
    WHERE c.deleted_at IS NULL
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_action_permissions existing
          WHERE existing.module_action_id = @act_close
            AND existing.role_id = r.id
            AND existing.company_id = c.id
      );
END;

-- 5. Track Migration Version
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'CAREER_PAGE_SETUP_MODULE_V1')
BEGIN
    INSERT dbo.hrms_setup_versions (version_key)
    VALUES ('CAREER_PAGE_SETUP_MODULE_V1');
END;

COMMIT TRANSACTION;
