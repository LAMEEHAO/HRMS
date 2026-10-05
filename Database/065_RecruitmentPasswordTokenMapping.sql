-- Align the existing reset service with the baseline's binary SHA-256 storage.
-- Older AuthenticationSupport-only installations used hexadecimal char(64).
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.password_reset_tokens') AND name='token_hash' AND TYPE_NAME(system_type_id) IN ('char','varchar','nvarchar','nchar'))
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.password_reset_tokens WHERE LEN(token_hash)<>64 OR TRY_CONVERT(varbinary(32),token_hash,2) IS NULL)
        THROW 55266,'Existing password token hashes require manual format review; no data changed.',1;
    IF EXISTS (SELECT 1 FROM sys.index_columns ic JOIN sys.indexes i ON i.object_id=ic.object_id AND i.index_id=ic.index_id
        WHERE i.object_id=OBJECT_ID('dbo.password_reset_tokens') AND ic.column_id=COLUMNPROPERTY(i.object_id,'token_hash','ColumnId')
        AND (SELECT COUNT(*) FROM sys.index_columns c WHERE c.object_id=i.object_id AND c.index_id=i.index_id)>1)
        THROW 55267,'Custom password token index requires manual migration; no data changed.',1;
    DECLARE @drop nvarchar(max)=N'';
    SELECT @drop=@drop+CASE WHEN i.is_unique_constraint=1 THEN N'ALTER TABLE dbo.password_reset_tokens DROP CONSTRAINT '+QUOTENAME(i.name)+N';'
        ELSE N'DROP INDEX '+QUOTENAME(i.name)+N' ON dbo.password_reset_tokens;' END
    FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
    WHERE i.object_id=OBJECT_ID('dbo.password_reset_tokens') AND ic.column_id=COLUMNPROPERTY(i.object_id,'token_hash','ColumnId');
    EXEC sp_executesql @drop;
    -- Hexadecimal is ASCII: normalize Unicode installations before binary conversion.
    ALTER TABLE dbo.password_reset_tokens ALTER COLUMN token_hash char(64) NOT NULL;
    ALTER TABLE dbo.password_reset_tokens ALTER COLUMN token_hash varbinary(64) NOT NULL;
    EXEC(N'UPDATE dbo.password_reset_tokens SET token_hash=CONVERT(varbinary(32),CONVERT(varchar(64),token_hash),2);');
    CREATE UNIQUE INDEX UX_password_reset_tokens_token_hash ON dbo.password_reset_tokens(token_hash);
END;
COMMIT;
