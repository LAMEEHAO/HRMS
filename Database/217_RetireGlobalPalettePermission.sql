SET XACT_ABORT ON;
SET NOCOUNT ON;

-- Palette changes now use the active company's Company Settings Edit permission.
-- Keep historical grants for audit, with their action inactive.
UPDATE action
SET is_active = 0,
    updated_at = SYSDATETIMEOFFSET()
FROM dbo.module_actions AS action
JOIN dbo.modules AS module ON module.id = action.module_id
WHERE action.action_code = N'theme.manage'
  AND action.is_active = 1
  AND action.deleted_at IS NULL
  AND module.module_code IN (N'SYSTEM_PARAMETER_GLOBAL', N'SYSTEM_PARAMETER_SETUP');
