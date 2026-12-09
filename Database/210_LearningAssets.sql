SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.learning_assets', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.learning_assets (
        id uniqueidentifier NOT NULL CONSTRAINT PK_learning_assets PRIMARY KEY,
        url nvarchar(500) NOT NULL,
        folder nvarchar(30) NOT NULL,
        stored_name nvarchar(260) NOT NULL,
        content_type nvarchar(100) NOT NULL,
        size_bytes bigint NOT NULL,
        content varbinary(max) NOT NULL,
        created_at datetimeoffset NOT NULL CONSTRAINT DF_learning_assets_created_at DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT UQ_learning_assets_url UNIQUE (url),
        CONSTRAINT CK_learning_assets_folder CHECK (folder IN (N'images', N'thumbnails', N'pdf', N'slides')),
        CONSTRAINT CK_learning_assets_size CHECK (size_bytes BETWEEN 1 AND 26214400 AND DATALENGTH(content) = size_bytes)
    );
    CREATE INDEX IX_learning_assets_folder_created ON dbo.learning_assets (folder, created_at);
END;

COMMIT TRANSACTION;
