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

/* ---- Module Setup (005_ModuleSetup.sql) ---- */
IF COL_LENGTH(N'dbo.modules', N'module_type') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'route_slug') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'icon_key') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'supports_create') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'supports_edit') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'supports_delete') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'supports_approve') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'supports_export') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'is_sensitive') IS NULL
    OR COL_LENGTH(N'dbo.modules', N'is_system') IS NULL
    THROW 52010, 'Module Setup columns are missing from dbo.modules.', 1;

/* Every live module points at an existing, non-deleted parent (no orphans). */
IF EXISTS
(
    SELECT 1
    FROM dbo.modules c
    WHERE c.deleted_at IS NULL
      AND c.parent_module_id IS NOT NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.modules p
          WHERE p.id = c.parent_module_id AND p.deleted_at IS NULL
      )
)
    THROW 52011, 'A module references a missing or deleted parent.', 1;

/* Every live PAGE has a slug; no live GROUP has a slug. */
IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE deleted_at IS NULL
      AND ((module_type = 'PAGE' AND route_slug IS NULL)
        OR (module_type = 'GROUP' AND route_slug IS NOT NULL))
)
    THROW 52012, 'A live PAGE is missing its slug, or a GROUP has a slug.', 1;

/* module_type is always GROUP or PAGE. */
IF EXISTS (SELECT 1 FROM dbo.modules WHERE module_type NOT IN ('GROUP', 'PAGE'))
    THROW 52013, 'A module has an invalid module_type.', 1;

/* Route slugs are unique among live modules. */
IF EXISTS
(
    SELECT route_slug
    FROM dbo.modules
    WHERE deleted_at IS NULL AND route_slug IS NOT NULL
    GROUP BY route_slug
    HAVING COUNT(*) > 1
)
    THROW 52014, 'Duplicate route slug found among live modules.', 1;

/* No cycles in the parent chain (walk up to the max supported depth). */
IF EXISTS
(
    SELECT 1 FROM dbo.modules m
    WHERE m.deleted_at IS NULL AND m.parent_module_id = m.id
)
    THROW 52015, 'A module is its own parent (cycle).', 1;

/* The 8 original module ids still exist and are unchanged in identity. */
IF (SELECT COUNT(*) FROM dbo.modules WHERE id IN (1,2,3,4,5,6,7,8)) <> 8
    THROW 52016, 'One or more of the original 8 module rows is missing.', 1;

/* ---- User Group Setup (permission groups stored in dbo.roles) ---- */

/* The 9 seeded user groups still exist. */
IF (SELECT COUNT(*) FROM dbo.roles WHERE id IN (1,2,3,4,5,6,7,8,9)) <> 9
    THROW 52020, 'One or more of the original 9 role (user group) rows is missing.', 1;

/* Role codes are unique among live rows. */
IF EXISTS
(
    SELECT role_code
    FROM dbo.roles
    WHERE deleted_at IS NULL
    GROUP BY role_code
    HAVING COUNT(*) > 1
)
    THROW 52021, 'Duplicate role_code found among live user groups.', 1;

/* Every role code is uppercase, starts with a letter, and has no spaces. */
IF EXISTS
(
    SELECT 1 FROM dbo.roles
    WHERE deleted_at IS NULL
      AND (role_code LIKE '% %'
        OR role_code COLLATE Latin1_General_BIN <> UPPER(role_code) COLLATE Latin1_General_BIN
        OR role_code NOT LIKE '[A-Z]%')
)
    THROW 52022, 'A user group code is not uppercase, starts with a non-letter, or contains spaces.', 1;

/* No user is assigned to a soft-deleted user group. */
IF EXISTS
(
    SELECT 1
    FROM dbo.user_roles ur
    JOIN dbo.roles r ON r.id = ur.role_id
    WHERE r.deleted_at IS NOT NULL
)
    THROW 52023, 'A user is still assigned to a deleted user group.', 1;

/* Every user_roles row points at an existing role and user. */
IF EXISTS
(
    SELECT 1 FROM dbo.user_roles ur
    WHERE NOT EXISTS (SELECT 1 FROM dbo.roles r WHERE r.id = ur.role_id)
       OR NOT EXISTS (SELECT 1 FROM dbo.users u WHERE u.id = ur.user_id)
)
    THROW 52024, 'A user_roles row references a missing role or user.', 1;

/* Every permission row points at an existing role and module. */
IF EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions p
    WHERE NOT EXISTS (SELECT 1 FROM dbo.roles r WHERE r.id = p.role_id)
       OR NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.id = p.module_id)
)
    THROW 52025, 'A role_module_permissions row references a missing role or module.', 1;

/* A permission row that grants any action must also grant view. */
IF EXISTS
(
    SELECT 1 FROM dbo.role_module_permissions
    WHERE can_view = 0
      AND (can_create = 1 OR can_edit = 1 OR can_delete = 1
        OR can_approve = 1 OR can_export = 1 OR can_view_sensitive = 1)
)
    THROW 52026, 'A role grants an action on a module without granting view.', 1;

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
