/*
    HQ HRMS - Onboarding User Groups Setup & Restricted Roles Table Migration (187)

    1. Creates dbo.seq_recruitment_restricted_roles and dbo.recruitment_restricted_roles.
       No rows are pre-seeded (Option B / Option 1: all active groups start checked/assignable).
    2. Creates child setup module RECRUITMENT_USER_GROUPS_SETUP under RECRUITMENT_SETUP
       with route 'recruitment-user-groups-setup' and supports_edit = 1.
    3. Grants default view/edit permissions matching OFFER_APPROVAL_SETUP, COMPANY_USER_ACCESS_GROUP_SETUP,
       and RECRUITMENT_SETUP for existing companies and company-agnostic defaults.
    4. Records 'RECRUITMENT_RESTRICTED_ROLES_MODULE_V1' in dbo.hrms_setup_versions.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55500, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

-- 1. Sequence & company-scoped blocklist table
IF OBJECT_ID(N'dbo.seq_recruitment_restricted_roles', N'SO') IS NULL
    EXEC(N'CREATE SEQUENCE dbo.seq_recruitment_restricted_roles AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID(N'dbo.recruitment_restricted_roles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.recruitment_restricted_roles
    (
        id bigint NOT NULL CONSTRAINT DF_recruitment_restricted_roles_id DEFAULT (NEXT VALUE FOR dbo.seq_recruitment_restricted_roles) PRIMARY KEY,
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        role_id bigint NOT NULL REFERENCES dbo.roles(id),
        created_at datetimeoffset(7) NOT NULL,
        created_by bigint NULL REFERENCES dbo.users(id),
        CONSTRAINT UQ_recruitment_restricted_roles_company_role UNIQUE (company_id, role_id)
    );
END;

DECLARE @setup_id bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code IN ('SYSTEM_COMPANY_ADMIN', 'IT_SETUP', 'SYSTEM', 'RECRUITMENT_SETUP', 'RECRUITMENT')
      AND deleted_at IS NULL
    ORDER BY CASE module_code
        WHEN 'SYSTEM_COMPANY_ADMIN' THEN 0
        WHEN 'RECRUITMENT_SETUP' THEN 1
        WHEN 'IT_SETUP' THEN 2
        WHEN 'SYSTEM' THEN 3
        ELSE 4
    END, id
);

IF @setup_id IS NULL
    THROW 55501, 'System Company Administration / Recruitment Setup container module could not be resolved.', 1;

-- 2. Insert or update child setup module RECRUITMENT_USER_GROUPS_SETUP under Current Company Administration
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'RECRUITMENT_USER_GROUPS_SETUP')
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
        'RECRUITMENT_USER_GROUPS_SETUP', N'Assignable User Groups', @setup_id,
        N'Configure which active HRMS user groups are assignable vs. restricted in the selected company.',
        40, 1, @now, 'PAGE', 'recruitment-user-groups-setup',
        0, 1, 0, 0,
        0, 0, 0, 'COMPANY', 'COMPANY'
    );
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET module_name = N'Assignable User Groups',
        parent_module_id = @setup_id,
        description = N'Configure which active HRMS user groups are assignable vs. restricted in the selected company.',
        sort_order = 40,
        is_active = 1,
        module_type = 'PAGE',
        route_slug = 'recruitment-user-groups-setup',
        supports_create = 0,
        supports_edit = 1,
        supports_delete = 0,
        supports_approve = 0,
        supports_export = 0,
        is_sensitive = 0,
        is_system = 0,
        workspace_scope = 'COMPANY',
        data_scope = 'COMPANY',
        deleted_at = NULL,
        updated_at = @now
    WHERE module_code = 'RECRUITMENT_USER_GROUPS_SETUP';
END;

DECLARE @module_id bigint = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'RECRUITMENT_USER_GROUPS_SETUP');

-- 3a. Copy permissions from OFFER_APPROVAL_SETUP or COMPANY_USER_ACCESS_GROUP_SETUP
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    src.company_id,
    src.role_id,
    @module_id,
    1, 0, MAX(CAST(src.can_edit AS int)), 0, 0, 0, 0
FROM dbo.role_module_permissions src
JOIN dbo.modules sm ON sm.id = src.module_id
JOIN dbo.roles r ON r.id = src.role_id
WHERE sm.module_code IN ('OFFER_APPROVAL_SETUP', 'COMPANY_USER_ACCESS_GROUP_SETUP')
  AND sm.deleted_at IS NULL
  AND r.deleted_at IS NULL
  AND src.can_view = 1
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @module_id
        AND existing.role_id = src.role_id
        AND ((existing.company_id IS NULL AND src.company_id IS NULL) OR existing.company_id = src.company_id)
  )
GROUP BY src.company_id, src.role_id;

-- 3b. Ensure roles with RECRUITMENT_SETUP access get view/edit access if not already granted
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT DISTINCT
    src.company_id,
    src.role_id,
    @module_id,
    1, 0, src.can_edit, 0, 0, 0, 0
FROM dbo.role_module_permissions src
JOIN dbo.modules sm ON sm.id = src.module_id
JOIN dbo.roles r ON r.id = src.role_id
WHERE sm.module_code = 'RECRUITMENT_SETUP'
  AND sm.deleted_at IS NULL
  AND r.deleted_at IS NULL
  AND src.can_view = 1
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = @module_id
        AND existing.role_id = src.role_id
        AND ((existing.company_id IS NULL AND src.company_id IS NULL) OR existing.company_id = src.company_id)
  );

-- 4. Record Migration Version
IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_RESTRICTED_ROLES_MODULE_V1')
    BEGIN
        INSERT dbo.hrms_setup_versions (version_key)
        VALUES ('RECRUITMENT_RESTRICTED_ROLES_MODULE_V1');
    END;
END;

COMMIT TRANSACTION;
