SET NOCOUNT ON;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'ASSET_MANAGEMENT'
      AND deleted_at IS NULL
      AND icon_key = 'assets'
)
    THROW 53991, 'Asset Management does not use the assets icon.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.modules asset_module
    JOIN dbo.modules recruitment_module
      ON recruitment_module.module_code = 'RECRUITMENT'
     AND recruitment_module.deleted_at IS NULL
    WHERE asset_module.module_code = 'ASSET_MANAGEMENT'
      AND asset_module.deleted_at IS NULL
      AND asset_module.icon_key = recruitment_module.icon_key
)
    THROW 53992, 'Asset Management and Recruitment still share the same icon.', 1;

PRINT 'Verified Asset Management has a distinct sidebar icon.';
