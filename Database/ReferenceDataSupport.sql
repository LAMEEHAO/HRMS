SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.reference_types', N'U') IS NULL
    THROW 52500, 'dbo.reference_types is required before HR Reference Data can be used.', 1;
IF OBJECT_ID(N'dbo.reference_values', N'U') IS NULL
    THROW 52501, 'dbo.reference_values is required before HR Reference Data can be used.', 1;

IF COL_LENGTH(N'dbo.reference_values', N'description') IS NULL
    ALTER TABLE dbo.reference_values ADD description nvarchar(1000) NULL;
GO

IF EXISTS (
    SELECT 1
    FROM dbo.reference_values
    WHERE deleted_at IS NULL
    GROUP BY reference_type_id, value_code
    HAVING COUNT(*) > 1)
    THROW 52502, 'Duplicate active Reference Codes exist inside the same Reference Type.', 1;
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.reference_values')
      AND name = N'UQ_reference_values_type_code')
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UQ_reference_values_type_code
        ON dbo.reference_values(reference_type_id, value_code)
        WHERE deleted_at IS NULL;
END;
GO

DECLARE @type_max bigint = ISNULL((SELECT MAX(id) FROM dbo.reference_types), 0);
DECLARE @type_sequence_value bigint = (
    SELECT TRY_CONVERT(bigint, current_value)
    FROM sys.sequences
    WHERE object_id = OBJECT_ID(N'dbo.seq_reference_types'));
IF @type_sequence_value IS NULL OR @type_sequence_value <= @type_max
BEGIN
    DECLARE @type_restart_sql nvarchar(200) =
        N'ALTER SEQUENCE dbo.seq_reference_types RESTART WITH '
        + CONVERT(nvarchar(30), @type_max + 1);
    EXEC sys.sp_executesql @type_restart_sql;
END;

DECLARE @value_max bigint = ISNULL((SELECT MAX(id) FROM dbo.reference_values), 0);
DECLARE @value_sequence_value bigint = (
    SELECT TRY_CONVERT(bigint, current_value)
    FROM sys.sequences
    WHERE object_id = OBJECT_ID(N'dbo.seq_reference_values'));
IF @value_sequence_value IS NULL OR @value_sequence_value <= @value_max
BEGIN
    DECLARE @value_restart_sql nvarchar(200) =
        N'ALTER SEQUENCE dbo.seq_reference_values RESTART WITH '
        + CONVERT(nvarchar(30), @value_max + 1);
    EXEC sys.sp_executesql @value_restart_sql;
END;
GO
