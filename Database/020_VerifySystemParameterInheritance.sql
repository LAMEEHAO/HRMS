SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF COL_LENGTH(N'dbo.system_settings', N'is_override') IS NULL
    THROW 53600, 'system_settings.is_override is missing.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.system_settings
    WHERE company_id IS NULL AND is_override = 1
      AND setting_key LIKE 'parameter.%' AND deleted_at IS NULL
)
    THROW 53601, 'Global parameters cannot be marked as company overrides.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'SYSTEM_PARAMETER_INHERITANCE_20260929_V1'
)
    THROW 53602, 'The parameter inheritance migration marker is missing.', 1;

PRINT 'System parameter inheritance verification passed.';
GO
