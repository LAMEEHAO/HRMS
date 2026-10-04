SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.data_protection_keys', N'U') IS NULL
    THROW 51000, 'dbo.data_protection_keys is missing.', 1;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.data_protection_keys')
      AND is_unique = 1
)
    THROW 51000, 'The data-protection friendly-name uniqueness constraint is missing.', 1;

SELECT COUNT_BIG(*) AS shared_key_count FROM dbo.data_protection_keys;
