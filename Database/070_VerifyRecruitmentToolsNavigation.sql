/* Read-only verification for the Recruitment Tools module split. */
SET NOCOUNT ON;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_TOOLS'
)
    THROW 55273, 'Recruitment Tools metadata is missing.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_TOOLS'
      AND deleted_at IS NULL
      AND (module_name <> N'Recruitment Tools'
           OR route_slug <> 'recruitment-tools'
           OR module_type <> 'PAGE'
           OR supports_create = 0
           OR supports_edit = 0
           OR supports_approve <> 0
           OR is_sensitive = 0)
)
    THROW 55274, 'The active Recruitment Tools module has invalid capability metadata.', 1;

IF EXISTS
(
    SELECT route_slug FROM dbo.modules
    WHERE deleted_at IS NULL AND route_slug IS NOT NULL
    GROUP BY route_slug HAVING COUNT(*) > 1
)
    THROW 55275, 'An active navigation route is duplicated.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RECRUITMENT_TOOLS_NAV_V1'
)
    THROW 55276, 'Recruitment Tools permission migration is missing.', 1;

SELECT module_code, module_name, route_slug, sort_order, data_scope,
       supports_create, supports_edit, supports_approve, is_sensitive,
       is_active, deleted_at
FROM dbo.modules
WHERE module_code = 'RECRUITMENT_TOOLS';

PRINT 'Recruitment Tools navigation and access-right metadata verified.';
