-- Retire only the obsolete editable branding parameter in every company/global scope.
-- Keep the previous values recoverable; do not alter company names or other settings.
-- Retain undeleted inactive rows as tombstones: an older running application uses
-- undeleted keys to decide whether to seed defaults. Deletion would recreate them.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
    THROW 53985, 'System settings must exist before retiring System Name.', 1;

DECLARE @now datetimeoffset(7) = SYSDATETIMEOFFSET();
UPDATE dbo.system_settings
SET is_active = 0, updated_at = @now
WHERE setting_key = 'parameter.system_name' AND is_active = 1;

PRINT CONCAT('Retired System Name settings: ', @@ROWCOUNT);
