/*
    HQ HRMS - Verify Career Page Setup Child Module and Permissions (117)
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS'
    THROW 55460, 'Run this verification against HRMS.', 1;

-- 1. Check Version Record
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'CAREER_PAGE_SETUP_MODULE_V1')
    THROW 55461, 'Version key CAREER_PAGE_SETUP_MODULE_V1 is missing.', 1;

-- 2. Check RECRUITMENT_SETUP parent module
DECLARE @setup_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_SETUP' AND deleted_at IS NULL);
IF @setup_id IS NULL
    THROW 55462, 'RECRUITMENT_SETUP module is missing.', 1;

-- 3. Check CAREER_PAGE_SETUP child module
IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'CAREER_PAGE_SETUP'
      AND parent_module_id = @setup_id
      AND route_slug = 'career-page-setup'
      AND is_active = 1
      AND deleted_at IS NULL
)
    THROW 55463, 'CAREER_PAGE_SETUP child module is missing, inactive, or misconfigured.', 1;

-- 4. Check Vacancy module actions
DECLARE @m_vacancies bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_VACANCIES' AND deleted_at IS NULL);
IF @m_vacancies IS NULL
    THROW 55464, 'RECRUITMENT_VACANCIES module is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.module_actions WHERE module_id = @m_vacancies AND action_code = 'vacancies.publish_posting' AND deleted_at IS NULL)
    THROW 55465, 'Action vacancies.publish_posting is missing under RECRUITMENT_VACANCIES.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.module_actions WHERE module_id = @m_vacancies AND action_code = 'vacancies.close' AND deleted_at IS NULL)
    THROW 55466, 'Action vacancies.close is missing under RECRUITMENT_VACANCIES.', 1;

-- 5. Check Permissions for HR_MANAGER and SUPER_ADMIN
DECLARE @career_setup_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'CAREER_PAGE_SETUP' AND deleted_at IS NULL);

IF NOT EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions p
    JOIN dbo.roles r ON r.id = p.role_id
    WHERE p.module_id = @career_setup_id
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
      AND p.can_view = 1
)
    THROW 55467, 'Default role module permissions for CAREER_PAGE_SETUP are missing.', 1;

PRINT 'Migration 117 (Career Page Setup Child Module and Permissions) verified successfully.';
