SET NOCOUNT ON;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.password_reset_tokens') AND name='token_hash' AND TYPE_NAME(system_type_id)='varbinary' AND max_length>=32)
    THROW 55268,'Password setup token binary mapping is unavailable.',1;
PRINT 'Password setup token SHA-256 mapping verified.';
