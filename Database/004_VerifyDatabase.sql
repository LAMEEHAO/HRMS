/* Fails setup if the bigint schema, relationships, or required development data are invalid. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.users', N'U') IS NULL
    OR OBJECT_ID(N'dbo.employees', N'U') IS NULL
    OR OBJECT_ID(N'dbo.companies', N'U') IS NULL
    THROW 52000, 'Required HRMS tables are missing.', 1;

IF EXISTS
(
    SELECT 1
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'id'
    JOIN sys.types ty ON ty.user_type_id = c.user_type_id
    WHERE s.name = N'dbo'
      AND EXISTS
      (
          SELECT 1
          FROM sys.indexes pk
          JOIN sys.index_columns ic
            ON ic.object_id = pk.object_id AND ic.index_id = pk.index_id
          WHERE pk.object_id = t.object_id
            AND pk.is_primary_key = 1
            AND ic.column_id = c.column_id
      )
      AND ty.name <> N'bigint'
)
    THROW 52001, 'A dbo primary-key id column is not bigint.', 1;

IF EXISTS
(
    SELECT 1
    FROM sys.foreign_key_columns fkc
    JOIN sys.columns child
      ON child.object_id = fkc.parent_object_id AND child.column_id = fkc.parent_column_id
    JOIN sys.types child_type ON child_type.user_type_id = child.user_type_id
    JOIN sys.columns parent
      ON parent.object_id = fkc.referenced_object_id AND parent.column_id = fkc.referenced_column_id
    WHERE parent.name = N'id'
      AND child_type.name <> N'bigint'
)
    THROW 52002, 'A foreign key that references an id column is not bigint.', 1;

IF EXISTS
(
    SELECT 1
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    JOIN sys.columns c ON c.object_id = t.object_id
    JOIN sys.types ty ON ty.user_type_id = c.user_type_id
    WHERE s.name = N'dbo'
      AND ty.name IN (N'varchar', N'nvarchar', N'char', N'nchar')
      AND
      (
          c.name = N'id'
          OR (c.name LIKE N'%[_]id' AND c.name <> N'request_id')
          OR c.name IN (N'created_by', N'updated_by')
      )
)
    THROW 52006, 'A stored internal identifier or audit user reference is still text.', 1;

IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE is_disabled = 1 OR is_not_trusted = 1)
    THROW 52003, 'One or more foreign keys are disabled or untrusted.', 1;

IF EXISTS
(
    SELECT 1
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'id'
    WHERE s.name = N'dbo'
      AND EXISTS
      (
          SELECT 1
          FROM sys.indexes pk
          JOIN sys.index_columns ic
            ON ic.object_id = pk.object_id AND ic.index_id = pk.index_id
          WHERE pk.object_id = t.object_id
            AND pk.is_primary_key = 1
            AND ic.column_id = c.column_id
      )
      AND c.default_object_id = 0
)
    THROW 52007, 'A primary-key id is missing its database-generated default.', 1;

IF OBJECT_ID(N'dbo.seq_hrms_user', N'SO') IS NOT NULL
    OR OBJECT_ID(N'dbo.seq_hrms_role', N'SO') IS NOT NULL
    OR OBJECT_ID(N'dbo.seq_hrms_user_role', N'SO') IS NOT NULL
    THROW 52008, 'Obsolete prefixed-ID sequences are still present.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.users)
    OR NOT EXISTS (SELECT 1 FROM dbo.employees)
    OR NOT EXISTS (SELECT 1 FROM dbo.companies)
    THROW 52004, 'Required development data was not installed.', 1;

IF OBJECT_ID(N'dbo.sp_next_hrms_business_number', N'P') IS NULL
    OR OBJECT_ID(N'dbo.business_number_counters', N'U') IS NULL
    THROW 52005, 'Business-number counter objects are missing.', 1;

IF COL_LENGTH(N'dbo.branches', N'site_type') IS NULL
    OR COL_LENGTH(N'dbo.branches', N'city') IS NULL
    OR COL_LENGTH(N'dbo.branches', N'phone') IS NULL
    OR COL_LENGTH(N'dbo.branches', N'email') IS NULL
    OR COL_LENGTH(N'dbo.branches', N'site_manager_id') IS NULL
    OR COL_LENGTH(N'dbo.branches', N'effective_date') IS NULL
    THROW 52009, 'Branch / Site master columns are missing.', 1;

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_branches_site_manager'
      AND parent_object_id = OBJECT_ID(N'dbo.branches'))
    THROW 52010, 'Branch / Site manager foreign key is missing.', 1;

IF COL_LENGTH(N'dbo.departments', N'branch_id') IS NULL
    OR COL_LENGTH(N'dbo.departments', N'description') IS NULL
    OR COL_LENGTH(N'dbo.departments', N'effective_date') IS NULL
    THROW 52011, 'Department master columns are missing.', 1;

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_departments_branch'
      AND parent_object_id = OBJECT_ID(N'dbo.departments'))
    THROW 52012, 'Department branch foreign key is missing.', 1;

IF COL_LENGTH(N'dbo.positions', N'employment_category_id') IS NULL
    OR COL_LENGTH(N'dbo.positions', N'job_description') IS NULL
    OR COL_LENGTH(N'dbo.positions', N'minimum_headcount') IS NULL
    THROW 52013, 'Position master columns are missing.', 1;

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = N'FK_positions_employment_category'
      AND parent_object_id = OBJECT_ID(N'dbo.positions'))
    THROW 52014, 'Position employment category foreign key is missing.', 1;

IF COL_LENGTH(N'dbo.job_grades', N'description') IS NULL
    THROW 52015, 'Job Grade description column is missing.', 1;

IF EXISTS (
    SELECT grade_code
    FROM dbo.job_grades
    WHERE deleted_at IS NULL
    GROUP BY grade_code
    HAVING COUNT(*) > 1)
    THROW 52016, 'Duplicate active Job Grade codes exist.', 1;

IF COL_LENGTH(N'dbo.reference_values', N'description') IS NULL
    THROW 52017, 'HR Reference Data description column is missing.', 1;

IF EXISTS (
    SELECT reference_type_id, value_code
    FROM dbo.reference_values
    WHERE deleted_at IS NULL
    GROUP BY reference_type_id, value_code
    HAVING COUNT(*) > 1)
    THROW 52018, 'Duplicate active Reference Codes exist inside a Reference Type.', 1;

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.reference_values')
      AND name = N'UQ_reference_values_type_code'
      AND is_unique = 1)
    THROW 52019, 'HR Reference Data type/code uniqueness index is missing.', 1;

DBCC CHECKCONSTRAINTS WITH ALL_CONSTRAINTS;
GO

SELECT
    DB_NAME() AS database_name,
    (SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID(N'dbo')) AS table_count,
    (SELECT COUNT(*) FROM dbo.companies) AS company_count,
    (SELECT COUNT(*) FROM dbo.employees) AS employee_count,
    (SELECT COUNT(*) FROM dbo.users) AS user_count,
    CAST(N'PASS' AS varchar(10)) AS verification;
GO
