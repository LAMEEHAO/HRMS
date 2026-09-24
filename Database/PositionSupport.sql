/* Idempotent schema support for HR Setup -> Position. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.positions', N'U') IS NULL
    THROW 52300, 'dbo.positions is required before Position support can be installed.', 1;
GO

IF COL_LENGTH(N'dbo.positions', N'employment_category_id') IS NULL
    ALTER TABLE dbo.positions ADD employment_category_id bigint NULL;
IF COL_LENGTH(N'dbo.positions', N'job_description') IS NULL
    ALTER TABLE dbo.positions ADD job_description nvarchar(max) NULL;
IF COL_LENGTH(N'dbo.positions', N'minimum_headcount') IS NULL
    ALTER TABLE dbo.positions ADD minimum_headcount int NOT NULL
        CONSTRAINT DF_positions_minimum_headcount DEFAULT (0) WITH VALUES;
GO

DECLARE @default_category_id bigint = (
    SELECT TOP (1) value.id
    FROM dbo.reference_values AS value
    INNER JOIN dbo.reference_types AS type ON type.id = value.reference_type_id
    WHERE type.type_code = 'EMPLOYMENT_TYPE'
      AND type.deleted_at IS NULL
      AND value.deleted_at IS NULL
      AND value.is_active = 1
    ORDER BY CASE WHEN value.value_code = 'FULL_TIME' THEN 0 ELSE 1 END,
             value.sort_order,
             value.id);

UPDATE dbo.positions
SET employment_category_id = @default_category_id
WHERE employment_category_id IS NULL
  AND @default_category_id IS NOT NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.default_constraints constraint_value
    INNER JOIN sys.columns column_value
        ON column_value.object_id = constraint_value.parent_object_id
       AND column_value.column_id = constraint_value.parent_column_id
    WHERE constraint_value.parent_object_id = OBJECT_ID(N'dbo.positions')
      AND column_value.name = N'minimum_headcount')
    ALTER TABLE dbo.positions ADD CONSTRAINT DF_positions_minimum_headcount
        DEFAULT (0) FOR minimum_headcount;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_positions_employment_category'
      AND parent_object_id = OBJECT_ID(N'dbo.positions'))
BEGIN
    ALTER TABLE dbo.positions WITH CHECK
    ADD CONSTRAINT FK_positions_employment_category
        FOREIGN KEY (employment_category_id) REFERENCES dbo.reference_values(id);
    ALTER TABLE dbo.positions CHECK CONSTRAINT FK_positions_employment_category;
END;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.positions')
      AND name = N'IX_positions_employment_category')
    CREATE INDEX IX_positions_employment_category
        ON dbo.positions(employment_category_id);
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.positions')
      AND name = N'CK_positions_minimum_headcount')
    ALTER TABLE dbo.positions WITH CHECK
    ADD CONSTRAINT CK_positions_minimum_headcount
        CHECK (minimum_headcount >= 0);
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'dbo.positions')
      AND name = N'CK_positions_headcount_range')
    ALTER TABLE dbo.positions WITH CHECK
    ADD CONSTRAINT CK_positions_headcount_range
        CHECK (headcount_limit IS NULL OR headcount_limit >= minimum_headcount);
GO
