SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
    THROW 53990, 'Modules must exist before updating the Asset Management icon.', 1;

UPDATE dbo.modules
SET icon_key = 'assets', updated_at = SYSDATETIMEOFFSET()
WHERE module_code = 'ASSET_MANAGEMENT'
  AND deleted_at IS NULL
  AND ISNULL(icon_key, '') <> 'assets';

PRINT CONCAT('Updated Asset Management icon rows: ', @@ROWCOUNT);
