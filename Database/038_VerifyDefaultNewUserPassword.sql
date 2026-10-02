SET NOCOUNT ON;

DECLARE @key varchar(150) = 'security.default_new_user_password';

IF (SELECT COUNT(*) FROM dbo.system_settings
    WHERE setting_key = @key AND company_id IS NULL AND deleted_at IS NULL) <> 1
    THROW 53800, 'Expected exactly one active global default new-user password setting.', 1;

IF EXISTS (SELECT 1 FROM dbo.system_settings
    WHERE setting_key = @key AND company_id IS NOT NULL AND deleted_at IS NULL)
    THROW 53801, 'Default new-user password must not have company-specific rows.', 1;

IF EXISTS (SELECT 1 FROM dbo.system_settings
    WHERE setting_key = @key AND company_id IS NULL AND deleted_at IS NULL
      AND (is_sensitive = 0 OR is_override = 1))
    THROW 53802, 'Default new-user password must be sensitive and global-only.', 1;

IF EXISTS (SELECT 1 FROM dbo.system_settings
    WHERE setting_key = @key AND value_json LIKE '%"value"%')
    THROW 53803, 'Readable value metadata is not allowed for the default new-user password.', 1;

PRINT 'Default new-user password parameter verification passed.';
