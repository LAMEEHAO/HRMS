/* Seed configurable permission action for the global HRMS colour theme switcher.
   Safe to re-run: preserves existing action grants and never re-grants revoked permissions. */
SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRANSACTION;

INSERT INTO dbo.module_actions (
    module_id,
    action_code,
    label,
    description,
    sort_order,
    is_active,
    created_at
)
SELECT
    m.id,
    N'theme.manage',
    N'Change HRMS colour theme',
    N'Switch the global HRMS colour theme and custom accent colour from the top bar.',
    50,
    1,
    SYSDATETIMEOFFSET()
FROM dbo.modules m
WHERE m.module_code IN ('SYSTEM_PARAMETER_GLOBAL', 'SYSTEM_PARAMETER_SETUP')
  AND m.deleted_at IS NULL
  AND NOT EXISTS (
      SELECT 1
      FROM dbo.module_actions existing
      WHERE existing.module_id = m.id
        AND existing.action_code = N'theme.manage'
  );

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM dbo.hrms_setup_versions
       WHERE version_key = 'SYSTEM_THEME_PERMISSION_V1'
   )
BEGIN
    INSERT INTO dbo.role_module_action_permissions (
        company_id,
        role_id,
        module_action_id,
        is_allowed,
        created_at
    )
    SELECT
        NULL,
        r.id,
        a.id,
        1,
        SYSDATETIMEOFFSET()
    FROM dbo.modules m
    INNER JOIN dbo.module_actions a
        ON a.module_id = m.id
       AND a.action_code = N'theme.manage'
       AND a.is_active = 1
       AND a.deleted_at IS NULL
    INNER JOIN dbo.role_module_permissions p
        ON p.module_id = m.id
       AND p.company_id IS NULL
       AND p.can_view = 1
    INNER JOIN dbo.roles r
        ON r.id = p.role_id
       AND r.is_active = 1
       AND r.deleted_at IS NULL
       AND r.role_code IN ('SYSTEM_DEVELOPER', 'SUPER_ADMIN')
    WHERE m.module_code IN ('SYSTEM_PARAMETER_GLOBAL', 'SYSTEM_PARAMETER_SETUP')
      AND m.deleted_at IS NULL
      AND NOT EXISTS (
          SELECT 1
          FROM dbo.role_module_action_permissions existingGrant
          WHERE existingGrant.company_id IS NULL
            AND existingGrant.role_id = r.id
            AND existingGrant.module_action_id = a.id
      );

    INSERT INTO dbo.hrms_setup_versions (version_key)
    VALUES ('SYSTEM_THEME_PERMISSION_V1');
END;

COMMIT TRANSACTION;
