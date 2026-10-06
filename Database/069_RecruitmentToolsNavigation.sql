/*
    HQ HRMS - split supporting recruitment tools from the five-stage pipeline.

    The new PAGE row is a real navigation and access-right boundary. Existing
    Recruitment Management rights are copied once so current authorized users
    do not unexpectedly lose access; later administrator changes are preserved.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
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
    THROW 55270, 'The Recruitment module tree is incomplete.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'recruitment-tools'
      AND module_code <> 'RECRUITMENT_TOOLS'
      AND deleted_at IS NULL
)
    THROW 55271, 'The recruitment-tools route is already in use.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'RECRUITMENT_TOOLS')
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
        'RECRUITMENT_TOOLS', N'Recruitment Tools', @group_id,
        N'Manage hiring requisitions, job postings, candidate invitations and recruitment delivery status.',
        2, 1, SYSDATETIMEOFFSET(), 'PAGE', 'recruitment-tools',
        1, 1, 0, 1, 0, 1, 1, 'COMPANY', 'COMPANY'
    );
END;

DECLARE @tools_id bigint =
(
    SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_TOOLS'
);

IF @tools_id IS NULL
    THROW 55272, 'Recruitment Tools metadata could not be created.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RECRUITMENT_TOOLS_NAV_V1'
)
BEGIN
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id, can_view, can_create, can_edit,
        can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT permission.company_id,
           permission.role_id,
           @tools_id,
           permission.can_view,
           permission.can_create,
           permission.can_edit,
           0,
           permission.can_approve,
           0,
           permission.can_view_sensitive
    FROM dbo.role_module_permissions permission
    WHERE permission.module_id = @management_id
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @tools_id
            AND existing.role_id = permission.role_id
            AND (existing.company_id = permission.company_id
                 OR (existing.company_id IS NULL AND permission.company_id IS NULL))
      );

    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('RECRUITMENT_TOOLS_NAV_V1');
END;

COMMIT TRANSACTION;
PRINT 'Recruitment Tools navigation and permission boundary created.';
