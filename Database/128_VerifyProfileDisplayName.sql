/* Read-only verification. No account names are seeded or overwritten. */
SET NOCOUNT ON;
IF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.users') AND name='display_name' AND TYPE_NAME(user_type_id)='nvarchar' AND max_length=120 AND is_nullable=1)
 THROW 55824,'Display name must be an optional nvarchar(60) presentation field.',1;
