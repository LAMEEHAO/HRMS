SET NOCOUNT ON;

IF OBJECT_ID('dbo.learning_assets', 'U') IS NULL
    THROW 55900, 'dbo.learning_assets table is missing.', 1;

IF COL_LENGTH('dbo.learning_assets', 'id') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'url') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'folder') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'stored_name') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'content_type') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'size_bytes') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'content') IS NULL
    OR COL_LENGTH('dbo.learning_assets', 'created_at') IS NULL
    THROW 55901, 'dbo.learning_assets is missing one or more required columns.', 1;

IF OBJECT_ID('dbo.UQ_learning_assets_url', 'UQ') IS NULL
    AND NOT EXISTS (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID('dbo.learning_assets')
          AND name = N'UQ_learning_assets_url'
          AND is_unique = 1)
    THROW 55902, 'UQ_learning_assets_url unique index/constraint is missing.', 1;

IF OBJECT_ID('dbo.CK_learning_assets_folder', 'C') IS NULL
    THROW 55903, 'CK_learning_assets_folder check constraint is missing.', 1;

IF OBJECT_ID('dbo.CK_learning_assets_size', 'C') IS NULL
    THROW 55904, 'CK_learning_assets_size check constraint is missing.', 1;

SELECT N'OK' AS Status;
