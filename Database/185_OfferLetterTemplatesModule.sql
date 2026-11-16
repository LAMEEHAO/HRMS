/*
    HQ HRMS - Offer Letter Templates Setup Child Module and Permissions Migration (185)

    1. Creates child setup module OFFER_LETTER_TEMPLATES under RECRUITMENT_SETUP with route 'offer-letter-templates'.
    2. Grants default view permission to roles that can view OFFER_APPROVAL_SETUP or RECRUITMENT_OFFERS,
       and ensures HR_MANAGER, SUPER_ADMIN, and SYSTEM_DEVELOPER have default view permission across active companies.
    3. Records 'OFFER_LETTER_TEMPLATES_MODULE_V1' in dbo.hrms_setup_versions.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55480, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @setup_id bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_SETUP'
      AND deleted_at IS NULL
    ORDER BY id
);

IF @setup_id IS NULL
BEGIN
    SET @setup_id =
    (
        SELECT TOP 1 id FROM dbo.modules
        WHERE module_code = 'RECRUITMENT'
          AND deleted_at IS NULL
        ORDER BY id
    );
END;

IF @setup_id IS NULL
    THROW 55481, 'Recruitment Setup module could not be resolved.', 1;

-- 1. Insert or update child setup module OFFER_LETTER_TEMPLATES under RECRUITMENT_SETUP
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'OFFER_LETTER_TEMPLATES')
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
        'OFFER_LETTER_TEMPLATES', N'Offer Letter Templates', @setup_id,
        N'Preview all 3 built-in employment offer letter templates (Standard Permanent, Fixed-Term Contract, Executive).',
        9, 1, @now, 'PAGE', 'offer-letter-templates',
        0, 0, 0, 0,
        0, 0, 0, 'COMPANY', 'COMPANY'
    );
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET module_name = N'Offer Letter Templates',
        parent_module_id = @setup_id,
        description = N'Preview all 3 built-in employment offer letter templates (Standard Permanent, Fixed-Term Contract, Executive).',
        sort_order = 9,
        is_active = 1,
        module_type = 'PAGE',
        route_slug = 'offer-letter-templates',
        supports_create = 0,
        supports_edit = 0,
        supports_delete = 0,
        supports_approve = 0,
        supports_export = 0,
        is_sensitive = 0,
        is_system = 0,
        workspace_scope = 'COMPANY',
        data_scope = 'COMPANY',
        deleted_at = NULL,
        updated_at = @now
    WHERE module_code = 'OFFER_LETTER_TEMPLATES';
END;

DECLARE @offer_templates_id bigint = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'OFFER_LETTER_TEMPLATES');

-- 2a. Copy view permission from OFFER_APPROVAL_SETUP or RECRUITMENT_OFFERS for matching (company_id, role_id)
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT DISTINCT
    src.company_id,
    src.role_id,
    @offer_templates_id,
    1, 0, 0, 0, 0, 0, 0
FROM dbo.role_module_permissions src
JOIN dbo.modules sm ON sm.id = src.module_id
JOIN dbo.roles r ON r.id = src.role_id
WHERE sm.module_code IN ('OFFER_APPROVAL_SETUP', 'RECRUITMENT_OFFERS')
  AND sm.deleted_at IS NULL
  AND r.deleted_at IS NULL
  AND src.can_view = 1
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @offer_templates_id
        AND existing.role_id = src.role_id
        AND ((existing.company_id IS NULL AND src.company_id IS NULL) OR existing.company_id = src.company_id)
  );

-- 2b. Ensure HR_MANAGER, SUPER_ADMIN, and SYSTEM_DEVELOPER have view access for all active companies
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    c.id,
    r.id,
    @offer_templates_id,
    1, 0, 0, 0, 0, 0, 0
FROM dbo.companies c
CROSS JOIN dbo.roles r
WHERE c.deleted_at IS NULL
  AND r.deleted_at IS NULL
  AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN', 'SYSTEM_DEVELOPER')
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @offer_templates_id
        AND existing.role_id = r.id
        AND existing.company_id = c.id
  );

-- Ensure company-agnostic (NULL company_id) rows for HR_MANAGER, SUPER_ADMIN, and SYSTEM_DEVELOPER if absent
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    NULL,
    r.id,
    @offer_templates_id,
    1, 0, 0, 0, 0, 0, 0
FROM dbo.roles r
WHERE r.deleted_at IS NULL
  AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN', 'SYSTEM_DEVELOPER')
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @offer_templates_id
        AND existing.role_id = r.id
        AND existing.company_id IS NULL
  );

-- 3. Record Migration Version
IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'OFFER_LETTER_TEMPLATES_MODULE_V1')
    BEGIN
        INSERT dbo.hrms_setup_versions (version_key)
        VALUES ('OFFER_LETTER_TEMPLATES_MODULE_V1');
    END;
END;

COMMIT TRANSACTION;
