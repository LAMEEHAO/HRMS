SET NOCOUNT ON;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_TOOLS'
      AND supports_approve = 0
      AND deleted_at IS NULL
)
    THROW 55290, 'Recruitment Tools must not expose requisition approval rights.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE route_slug = 'recruitment-management'
      AND supports_approve = 1
      AND deleted_at IS NULL
)
    THROW 55293, 'Recruitment Management must retain requisition approval rights.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    WHERE module_row.module_code = 'RECRUITMENT_TOOLS'
      AND module_row.deleted_at IS NULL
      AND permission.can_approve <> 0
)
    THROW 55291, 'Recruitment Tools still has approval grants.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'REQUISITION_SUPER_ADMIN_APPROVAL_V1'
)
    THROW 55292, 'The requisition approval migration marker is missing.', 1;

PRINT 'Recruitment requisition approval flow verified.';
