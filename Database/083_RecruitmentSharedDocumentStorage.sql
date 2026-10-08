-- Additive shared storage for candidate uploads. Existing local files and tables are untouched.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.recruitment_stored_files', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.recruitment_stored_files
    (
        file_key nvarchar(100) NOT NULL,
        file_data varbinary(max) NOT NULL,
        content_type nvarchar(100) NOT NULL,
        file_name nvarchar(255) NOT NULL,
        checksum varchar(64) NOT NULL,
        created_at datetimeoffset NOT NULL,
        CONSTRAINT PK_recruitment_stored_files PRIMARY KEY (file_key)
    );
END;
GO
