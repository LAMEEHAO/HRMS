IF OBJECT_ID(N'dbo.recruitment_stored_files', N'U') IS NULL
    THROW 51000, 'Shared recruitment document storage table is missing.', 1;
IF COL_LENGTH(N'dbo.recruitment_stored_files', N'file_key') <> 200
    OR COL_LENGTH(N'dbo.recruitment_stored_files', N'file_data') <> -1
    OR COL_LENGTH(N'dbo.recruitment_stored_files', N'content_type') <> 200
    OR COL_LENGTH(N'dbo.recruitment_stored_files', N'file_name') <> 510
    OR COL_LENGTH(N'dbo.recruitment_stored_files', N'checksum') <> 64
    OR COL_LENGTH(N'dbo.recruitment_stored_files', N'created_at') IS NULL
    THROW 51000, 'Shared recruitment document storage schema does not match the application.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.recruitment_stored_files') AND type = 'PK')
    THROW 51000, 'Shared recruitment document storage primary key is missing.', 1;
GO
