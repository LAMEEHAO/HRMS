/*
    HQ HRMS - Recruitment Form Fields Configuration Navigation and Module

    Creates the RECRUITMENT_FORM_FIELDS module under the RECRUITMENT group
    with route_slug 'form-fields-setup'. Copies permissions from Recruitment Management.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
BEGIN TRANSACTION;

DECLARE @group_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT'
      AND module_type = 'GROUP'
      AND deleted_at IS NULL
);
DECLARE @management_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE route_slug = 'recruitment-management'
      AND deleted_at IS NULL
);

IF @group_id IS NULL OR @management_id IS NULL
    THROW 55290, 'The Recruitment module tree is incomplete.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'form-fields-setup'
      AND module_code <> 'RECRUITMENT_FORM_FIELDS'
      AND deleted_at IS NULL
)
    THROW 55291, 'The form-fields-setup route is already in use.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'RECRUITMENT_FORM_FIELDS')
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
        'RECRUITMENT_FORM_FIELDS', N'Form Fields Setup', @group_id,
        N'Configure field display labels, visibility and mandatory requirements for recruitment forms.',
        7, 1, SYSDATETIMEOFFSET(), 'PAGE', 'form-fields-setup',
        1, 1, 0, 0, 0, 1, 1, 'COMPANY', 'COMPANY'
    );
END;

DECLARE @form_fields_id bigint =
(
    SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_FORM_FIELDS'
);

IF @form_fields_id IS NULL
    THROW 55292, 'Recruitment Form Fields metadata could not be created.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RECRUITMENT_FORM_FIELDS_NAV_V1'
)
BEGIN
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id, can_view, can_create, can_edit,
        can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT permission.company_id,
           permission.role_id,
           @form_fields_id,
           permission.can_view,
           permission.can_create,
           permission.can_edit,
           0,
           0,
           0,
           permission.can_view_sensitive
    FROM dbo.role_module_permissions permission
    WHERE permission.module_id = @management_id
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @form_fields_id
            AND existing.role_id = permission.role_id
            AND (existing.company_id = permission.company_id
                 OR (existing.company_id IS NULL AND permission.company_id IS NULL))
      );

    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('RECRUITMENT_FORM_FIELDS_NAV_V1');
END;

COMMIT TRANSACTION;
PRINT 'Recruitment Form Fields navigation and permission boundary created.';
