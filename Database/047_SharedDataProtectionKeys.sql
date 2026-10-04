SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.data_protection_keys', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.data_protection_keys
    (
        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_data_protection_keys PRIMARY KEY,
        friendly_name nvarchar(200) NOT NULL,
        key_xml nvarchar(max) NOT NULL,
        created_at datetimeoffset(7) NOT NULL CONSTRAINT DF_data_protection_keys_created_at DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_data_protection_keys_friendly_name UNIQUE (friendly_name)
    );
END;

COMMIT TRANSACTION;
