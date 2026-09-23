/* Idempotent schema support for HR Setup -> Branch / Site. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.branches', N'U') IS NULL
    THROW 52100, 'dbo.branches is required before Branch / Site support can be installed.', 1;
GO

IF COL_LENGTH(N'dbo.branches', N'site_type') IS NULL
    ALTER TABLE dbo.branches ADD site_type nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.branches', N'city') IS NULL
    ALTER TABLE dbo.branches ADD city nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.branches', N'phone') IS NULL
    ALTER TABLE dbo.branches ADD phone varchar(50) NULL;
IF COL_LENGTH(N'dbo.branches', N'email') IS NULL
    ALTER TABLE dbo.branches ADD email varchar(320) NULL;
IF COL_LENGTH(N'dbo.branches', N'site_manager_id') IS NULL
    ALTER TABLE dbo.branches ADD site_manager_id bigint NULL;
IF COL_LENGTH(N'dbo.branches', N'effective_date') IS NULL
    ALTER TABLE dbo.branches ADD effective_date date NULL;
GO

UPDATE dbo.branches
SET site_type = CASE WHEN is_head_office = 1 THEN N'Head Office' ELSE N'Branch Office' END
WHERE site_type IS NULL;

UPDATE dbo.branches
SET effective_date = CONVERT(date, created_at)
WHERE effective_date IS NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_branches_site_manager'
      AND parent_object_id = OBJECT_ID(N'dbo.branches'))
BEGIN
    ALTER TABLE dbo.branches WITH CHECK
    ADD CONSTRAINT FK_branches_site_manager
        FOREIGN KEY (site_manager_id) REFERENCES dbo.employees(id);
    ALTER TABLE dbo.branches CHECK CONSTRAINT FK_branches_site_manager;
END;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.branches')
      AND name = N'IX_branches_site_manager_id')
    CREATE INDEX IX_branches_site_manager_id ON dbo.branches(site_manager_id);
GO
