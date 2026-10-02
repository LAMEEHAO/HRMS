/*
    Global, securely hashed default password for employee login creation.
    The application writes only an ASP.NET Identity hash into passwordHash.
    This script never seeds, prints or handles a readable password.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
    THROW 53700, 'dbo.system_settings is missing. Run the baseline schema first.', 1;
IF OBJECT_ID(N'dbo.seq_system_settings', N'SO') IS NULL
    THROW 53701, 'dbo.seq_system_settings is missing. Run the baseline schema first.', 1;

DECLARE @key varchar(150) = 'security.default_new_user_password';
DECLARE @now datetimeoffset = sysdatetimeoffset();
DECLARE @max_id bigint = ISNULL((SELECT MAX(id) FROM dbo.system_settings), 0);
DECLARE @sequence_value bigint = (
    SELECT TRY_CONVERT(bigint, current_value)
    FROM sys.sequences
    WHERE object_id = OBJECT_ID(N'dbo.seq_system_settings'));
IF @sequence_value IS NULL OR @sequence_value <= @max_id
BEGIN
    DECLARE @restart_sql nvarchar(200) =
        N'ALTER SEQUENCE dbo.seq_system_settings RESTART WITH ' + CONVERT(nvarchar(30), @max_id + 1);
    EXEC sys.sp_executesql @restart_sql;
END;

/* The password is global-only. Recoverable soft deletion avoids destructive cleanup
   if a pre-release build accidentally created company-specific rows. */
UPDATE dbo.system_settings
SET deleted_at = COALESCE(deleted_at, @now),
    updated_at = @now
WHERE setting_key = @key
  AND company_id IS NOT NULL
  AND deleted_at IS NULL;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.system_settings
    WHERE setting_key = @key AND company_id IS NULL AND deleted_at IS NULL
)
BEGIN
    INSERT INTO dbo.system_settings
        (id, company_id, setting_key, value_json, description, is_sensitive,
         is_active, is_override, created_at, updated_at, created_by, updated_by, deleted_at)
    VALUES
        (NEXT VALUE FOR dbo.seq_system_settings, NULL, @key,
         N'{"name":"Default New User Password","category":"Security","dataType":"Password","editable":true,"passwordHash":null,"encryptedValue":null}',
         N'Temporary password used only when a new employee login account is created.',
         1, 1, 0, @now, NULL, NULL, NULL, NULL);
END;
ELSE
BEGIN
    UPDATE dbo.system_settings
    SET is_sensitive = 1,
        is_active = 1,
        is_override = 0,
        description = N'Temporary password used only when a new employee login account is created.'
    WHERE setting_key = @key AND company_id IS NULL AND deleted_at IS NULL;
END;

PRINT 'Global hashed default new-user password parameter is ready.';
