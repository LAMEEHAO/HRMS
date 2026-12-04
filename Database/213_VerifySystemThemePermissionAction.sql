/* Verify that theme.manage module action is present and active on global/system parameter setup. */
SET NOCOUNT ON;

IF OBJECT_ID('dbo.module_actions', 'U') IS NULL
    THROW 57100, N'dbo.module_actions is required for theme permission verification.', 1;

IF EXISTS (
    SELECT 1
    FROM dbo.modules m
    WHERE m.module_code IN ('SYSTEM_PARAMETER_GLOBAL', 'SYSTEM_PARAMETER_SETUP')
      AND m.is_active = 1
      AND m.deleted_at IS NULL
      AND NOT EXISTS (
          SELECT 1
          FROM dbo.module_actions a
          WHERE a.module_id = m.id
            AND a.action_code = N'theme.manage'
            AND a.is_active = 1
            AND a.deleted_at IS NULL
      )
)
    THROW 57101, N'theme.manage action is missing or inactive on an active System Parameter module.', 1;

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM dbo.hrms_setup_versions
       WHERE version_key = 'SYSTEM_THEME_PERMISSION_V1'
   )
    THROW 57102, N'SYSTEM_THEME_PERMISSION_V1 version key is missing from dbo.hrms_setup_versions.', 1;

PRINT 'Verification 213 passed: theme.manage action and setup version verified.';
