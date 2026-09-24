/*
    HQ HRMS - internal identifier migration

    Converts every dbo table whose single-column primary key is a varchar/nvarchar
    column named id to bigint. All declared foreign keys that reference those keys,
    audit user references, users.lock_reason_id, and audit_logs.entity_id are migrated
    in the same transaction. Existing IDs are deterministically resequenced from 1.

    Safe deployment requirements:
      * Take and verify a full database backup first.
      * Stop all application writers while this script runs.
      * Run with a login that can alter the dbo schema.

    The script is repeatable. If no string primary keys remain, the identifier section
    is skipped; the business-number counter objects are still verified.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRY
    BEGIN TRANSACTION;

    CREATE TABLE #TargetTables
    (
        object_id   int           NOT NULL PRIMARY KEY,
        schema_name sysname       NOT NULL,
        table_name  sysname       NOT NULL,
        pk_name     sysname       NOT NULL
    );

    INSERT #TargetTables (object_id, schema_name, table_name, pk_name)
    SELECT t.object_id, s.name, t.name, pk.name
    FROM sys.tables t
    INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
    INNER JOIN sys.indexes pk ON pk.object_id = t.object_id AND pk.is_primary_key = 1
    INNER JOIN sys.index_columns pic
        ON pic.object_id = pk.object_id AND pic.index_id = pk.index_id AND pic.key_ordinal = 1
    INNER JOIN sys.columns idc
        ON idc.object_id = pic.object_id AND idc.column_id = pic.column_id AND idc.name = N'id'
    INNER JOIN sys.types idt ON idt.user_type_id = idc.user_type_id
    WHERE s.name = N'dbo'
      AND idt.name IN (N'varchar', N'nvarchar')
      AND NOT EXISTS
      (
          SELECT 1
          FROM sys.index_columns another
          WHERE another.object_id = pk.object_id
            AND another.index_id = pk.index_id
            AND another.key_ordinal > 1
      );

    IF EXISTS (SELECT 1 FROM #TargetTables)
    BEGIN
        CREATE TABLE #IdMap
        (
            parent_object_id int             NOT NULL,
            old_id           nvarchar(400)   NOT NULL,
            new_id           bigint          NOT NULL,
            CONSTRAINT PK_IdMap PRIMARY KEY (parent_object_id, old_id),
            CONSTRAINT UQ_IdMap_New UNIQUE (parent_object_id, new_id)
        );

        DECLARE @objectId int;
        DECLARE @schema sysname;
        DECLARE @table sysname;
        DECLARE @sql nvarchar(max);

        DECLARE target_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT object_id, schema_name, table_name FROM #TargetTables ORDER BY object_id;
        OPEN target_cursor;
        FETCH NEXT FROM target_cursor INTO @objectId, @schema, @table;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'
                INSERT #IdMap (parent_object_id, old_id, new_id)
                SELECT @objectId, CONVERT(nvarchar(400), id),
                       ROW_NUMBER() OVER
                       (
                           ORDER BY
                               COALESCE(TRY_CONVERT(bigint,
                                   SUBSTRING(CONVERT(nvarchar(400), id),
                                             CHARINDEX(''-'', CONVERT(nvarchar(400), id)) + 1, 400)),
                                        9223372036854775807),
                               CONVERT(nvarchar(400), id)
                       )
                FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N';';
            EXEC sys.sp_executesql @sql, N'@objectId int', @objectId;
            FETCH NEXT FROM target_cursor INTO @objectId, @schema, @table;
        END;
        CLOSE target_cursor;
        DEALLOCATE target_cursor;

        CREATE TABLE #ForeignKeyDefinitions
        (
            row_no     int IDENTITY(1,1) NOT NULL PRIMARY KEY,
            drop_sql   nvarchar(max) NOT NULL,
            create_sql nvarchar(max) NOT NULL
        );

        DECLARE @fkObjectId int;
        DECLARE @fkName sysname;
        DECLARE @childSchema sysname;
        DECLARE @childTable sysname;
        DECLARE @parentSchema sysname;
        DECLARE @parentTable sysname;
        DECLARE @childColumns nvarchar(max);
        DECLARE @parentColumns nvarchar(max);
        DECLARE @deleteAction nvarchar(60);
        DECLARE @updateAction nvarchar(60);
        DECLARE @notForReplication bit;

        DECLARE fk_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT DISTINCT fk.object_id, fk.name,
                   OBJECT_SCHEMA_NAME(fk.parent_object_id), OBJECT_NAME(fk.parent_object_id),
                   OBJECT_SCHEMA_NAME(fk.referenced_object_id), OBJECT_NAME(fk.referenced_object_id),
                   fk.delete_referential_action_desc, fk.update_referential_action_desc,
                   fk.is_not_for_replication
            FROM sys.foreign_keys fk
            WHERE EXISTS
            (
                SELECT 1
                FROM sys.foreign_key_columns fkc
                INNER JOIN #TargetTables target ON target.object_id = fkc.referenced_object_id
                INNER JOIN sys.columns parent_column
                    ON parent_column.object_id = fkc.referenced_object_id
                   AND parent_column.column_id = fkc.referenced_column_id
                   AND parent_column.name = N'id'
                WHERE fkc.constraint_object_id = fk.object_id
            )
            ORDER BY fk.object_id;
        OPEN fk_cursor;
        FETCH NEXT FROM fk_cursor INTO @fkObjectId, @fkName, @childSchema, @childTable,
            @parentSchema, @parentTable, @deleteAction, @updateAction, @notForReplication;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SELECT @childColumns = STRING_AGG(CONVERT(nvarchar(max), QUOTENAME(child_column.name)), N', ')
                       WITHIN GROUP (ORDER BY fkc.constraint_column_id),
                   @parentColumns = STRING_AGG(CONVERT(nvarchar(max), QUOTENAME(parent_column.name)), N', ')
                       WITHIN GROUP (ORDER BY fkc.constraint_column_id)
            FROM sys.foreign_key_columns fkc
            INNER JOIN sys.columns child_column
                ON child_column.object_id = fkc.parent_object_id
               AND child_column.column_id = fkc.parent_column_id
            INNER JOIN sys.columns parent_column
                ON parent_column.object_id = fkc.referenced_object_id
               AND parent_column.column_id = fkc.referenced_column_id
            WHERE fkc.constraint_object_id = @fkObjectId;

            INSERT #ForeignKeyDefinitions (drop_sql, create_sql)
            VALUES
            (
                N'ALTER TABLE ' + QUOTENAME(@childSchema) + N'.' + QUOTENAME(@childTable) +
                    N' DROP CONSTRAINT ' + QUOTENAME(@fkName) + N';',
                N'ALTER TABLE ' + QUOTENAME(@childSchema) + N'.' + QUOTENAME(@childTable) +
                    N' WITH CHECK ADD CONSTRAINT ' + QUOTENAME(@fkName) +
                    N' FOREIGN KEY (' + @childColumns + N') REFERENCES ' +
                    QUOTENAME(@parentSchema) + N'.' + QUOTENAME(@parentTable) +
                    N' (' + @parentColumns + N')' +
                    CASE @deleteAction WHEN N'CASCADE' THEN N' ON DELETE CASCADE'
                        WHEN N'SET_NULL' THEN N' ON DELETE SET NULL'
                        WHEN N'SET_DEFAULT' THEN N' ON DELETE SET DEFAULT' ELSE N'' END +
                    CASE @updateAction WHEN N'CASCADE' THEN N' ON UPDATE CASCADE'
                        WHEN N'SET_NULL' THEN N' ON UPDATE SET NULL'
                        WHEN N'SET_DEFAULT' THEN N' ON UPDATE SET DEFAULT' ELSE N'' END +
                    CASE WHEN @notForReplication = 1 THEN N' NOT FOR REPLICATION' ELSE N'' END + N'; ' +
                    N'ALTER TABLE ' + QUOTENAME(@childSchema) + N'.' + QUOTENAME(@childTable) +
                    N' CHECK CONSTRAINT ' + QUOTENAME(@fkName) + N';'
            );

            FETCH NEXT FROM fk_cursor INTO @fkObjectId, @fkName, @childSchema, @childTable,
                @parentSchema, @parentTable, @deleteAction, @updateAction, @notForReplication;
        END;
        CLOSE fk_cursor;
        DEALLOCATE fk_cursor;

        CREATE TABLE #ForeignKeyColumns
        (
            child_object_id  int     NOT NULL,
            child_column     sysname NOT NULL,
            parent_object_id int     NOT NULL,
            CONSTRAINT PK_ForeignKeyColumns
                PRIMARY KEY (child_object_id, child_column, parent_object_id)
        );

        INSERT #ForeignKeyColumns (child_object_id, child_column, parent_object_id)
        SELECT DISTINCT fkc.parent_object_id, child.name, fkc.referenced_object_id
        FROM sys.foreign_key_columns fkc
        INNER JOIN #TargetTables target ON target.object_id = fkc.referenced_object_id
        INNER JOIN sys.columns parent
            ON parent.object_id = fkc.referenced_object_id
           AND parent.column_id = fkc.referenced_column_id
           AND parent.name = N'id'
        INNER JOIN sys.columns child
            ON child.object_id = fkc.parent_object_id AND child.column_id = fkc.parent_column_id;

        CREATE TABLE #ConversionColumns
        (
            object_id    int      NOT NULL,
            column_id    int      NOT NULL,
            schema_name  sysname  NOT NULL,
            table_name   sysname  NOT NULL,
            column_name  sysname  NOT NULL,
            is_nullable  bit      NOT NULL,
            CONSTRAINT PK_ConversionColumns PRIMARY KEY (object_id, column_id)
        );

        INSERT #ConversionColumns
            (object_id, column_id, schema_name, table_name, column_name, is_nullable)
        SELECT c.object_id, c.column_id, target.schema_name, target.table_name, c.name, c.is_nullable
        FROM #TargetTables target
        INNER JOIN sys.columns c ON c.object_id = target.object_id AND c.name = N'id';

        INSERT #ConversionColumns
            (object_id, column_id, schema_name, table_name, column_name, is_nullable)
        SELECT DISTINCT child_column.object_id, child_column.column_id,
               OBJECT_SCHEMA_NAME(child_column.object_id), OBJECT_NAME(child_column.object_id),
               child_column.name, child_column.is_nullable
        FROM sys.foreign_key_columns fkc
        INNER JOIN #TargetTables target ON target.object_id = fkc.referenced_object_id
        INNER JOIN sys.columns parent_column
            ON parent_column.object_id = fkc.referenced_object_id
           AND parent_column.column_id = fkc.referenced_column_id
           AND parent_column.name = N'id'
        INNER JOIN sys.columns child_column
            ON child_column.object_id = fkc.parent_object_id
           AND child_column.column_id = fkc.parent_column_id
        INNER JOIN sys.types child_type ON child_type.user_type_id = child_column.user_type_id
        WHERE child_type.name IN (N'varchar', N'nvarchar')
          AND NOT EXISTS
          (
              SELECT 1 FROM #ConversionColumns existing
              WHERE existing.object_id = child_column.object_id
                AND existing.column_id = child_column.column_id
          );

        INSERT #ConversionColumns
            (object_id, column_id, schema_name, table_name, column_name, is_nullable)
        SELECT c.object_id, c.column_id, s.name, t.name, c.name, c.is_nullable
        FROM sys.columns c
        INNER JOIN sys.tables t ON t.object_id = c.object_id
        INNER JOIN sys.schemas s ON s.schema_id = t.schema_id AND s.name = N'dbo'
        INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
        WHERE ty.name IN (N'varchar', N'nvarchar')
          AND
          (
              c.name IN (N'created_by', N'updated_by')
              OR (t.name = N'users' AND c.name = N'lock_reason_id')
              OR (t.name = N'audit_logs' AND c.name = N'entity_id')
          )
          AND NOT EXISTS
          (
              SELECT 1 FROM #ConversionColumns existing
              WHERE existing.object_id = c.object_id AND existing.column_id = c.column_id
          );

        CREATE TABLE #CheckDefinitions
        (
            row_no     int IDENTITY(1,1) NOT NULL PRIMARY KEY,
            drop_sql   nvarchar(max) NOT NULL,
            create_sql nvarchar(max) NOT NULL
        );

        INSERT #CheckDefinitions (drop_sql, create_sql)
        SELECT N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(cc.parent_object_id)) + N'.' +
                   QUOTENAME(OBJECT_NAME(cc.parent_object_id)) + N' DROP CONSTRAINT ' + QUOTENAME(cc.name) + N';',
               N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(cc.parent_object_id)) + N'.' +
                   QUOTENAME(OBJECT_NAME(cc.parent_object_id)) + N' WITH CHECK ADD CONSTRAINT ' +
                   QUOTENAME(cc.name) + N' CHECK ' + cc.definition + N';'
        FROM sys.check_constraints cc
        WHERE EXISTS
        (
            SELECT 1 FROM #ConversionColumns c WHERE c.object_id = cc.parent_object_id
        );

        CREATE TABLE #DefaultDefinitions
        (
            row_no     int IDENTITY(1,1) NOT NULL PRIMARY KEY,
            drop_sql   nvarchar(max) NOT NULL,
            create_sql nvarchar(max) NOT NULL
        );

        INSERT #DefaultDefinitions (drop_sql, create_sql)
        SELECT N'ALTER TABLE ' + QUOTENAME(c.schema_name) + N'.' + QUOTENAME(c.table_name) +
                   N' DROP CONSTRAINT ' + QUOTENAME(dc.name) + N';',
               N'ALTER TABLE ' + QUOTENAME(c.schema_name) + N'.' + QUOTENAME(c.table_name) +
                   N' ADD CONSTRAINT ' + QUOTENAME(dc.name) + N' DEFAULT ' + dc.definition +
                   N' FOR ' + QUOTENAME(c.column_name) + N';'
        FROM #ConversionColumns c
        INNER JOIN sys.columns sc ON sc.object_id = c.object_id AND sc.column_id = c.column_id
        INNER JOIN sys.default_constraints dc ON dc.object_id = sc.default_object_id;

        CREATE TABLE #IndexDefinitions
        (
            row_no     int IDENTITY(1,1) NOT NULL PRIMARY KEY,
            drop_sql   nvarchar(max) NOT NULL,
            create_sql nvarchar(max) NOT NULL
        );

        DECLARE @indexObjectId int;
        DECLARE @indexId int;
        DECLARE @indexName sysname;
        DECLARE @isPrimary bit;
        DECLARE @isUniqueConstraint bit;
        DECLARE @isUnique bit;
        DECLARE @indexType nvarchar(60);
        DECLARE @filter nvarchar(max);
        DECLARE @keyColumns nvarchar(max);
        DECLARE @includeColumns nvarchar(max);

        DECLARE index_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT DISTINCT i.object_id, i.index_id, i.name, i.is_primary_key,
                   i.is_unique_constraint, i.is_unique, i.type_desc, i.filter_definition
            FROM sys.indexes i
            WHERE i.index_id > 0
              AND i.is_hypothetical = 0
              AND EXISTS
              (
                  SELECT 1
                  FROM sys.index_columns ic
                  INNER JOIN #ConversionColumns c
                      ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id
              )
            ORDER BY i.object_id, i.index_id;
        OPEN index_cursor;
        FETCH NEXT FROM index_cursor INTO @indexObjectId, @indexId, @indexName,
            @isPrimary, @isUniqueConstraint, @isUnique, @indexType, @filter;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SELECT @schema = OBJECT_SCHEMA_NAME(@indexObjectId), @table = OBJECT_NAME(@indexObjectId);
            SELECT @keyColumns = STRING_AGG(
                       CONVERT(nvarchar(max), QUOTENAME(col.name) +
                           CASE WHEN ic.is_descending_key = 1 THEN N' DESC' ELSE N' ASC' END), N', ')
                       WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.index_columns ic
            INNER JOIN sys.columns col ON col.object_id = ic.object_id AND col.column_id = ic.column_id
            WHERE ic.object_id = @indexObjectId AND ic.index_id = @indexId AND ic.key_ordinal > 0;

            SELECT @includeColumns = STRING_AGG(CONVERT(nvarchar(max), QUOTENAME(col.name)), N', ')
                       WITHIN GROUP (ORDER BY ic.index_column_id)
            FROM sys.index_columns ic
            INNER JOIN sys.columns col ON col.object_id = ic.object_id AND col.column_id = ic.column_id
            WHERE ic.object_id = @indexObjectId AND ic.index_id = @indexId AND ic.is_included_column = 1;

            IF @isPrimary = 1 OR @isUniqueConstraint = 1
            BEGIN
                INSERT #IndexDefinitions (drop_sql, create_sql)
                VALUES
                (
                    N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) +
                        N' DROP CONSTRAINT ' + QUOTENAME(@indexName) + N';',
                    N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) +
                        N' ADD CONSTRAINT ' + QUOTENAME(@indexName) +
                        CASE WHEN @isPrimary = 1 THEN N' PRIMARY KEY ' ELSE N' UNIQUE ' END +
                        CASE WHEN @indexType = N'CLUSTERED' THEN N'CLUSTERED' ELSE N'NONCLUSTERED' END +
                        N' (' + @keyColumns + N');'
                );
            END
            ELSE
            BEGIN
                INSERT #IndexDefinitions (drop_sql, create_sql)
                VALUES
                (
                    N'DROP INDEX ' + QUOTENAME(@indexName) + N' ON ' +
                        QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N';',
                    N'CREATE ' + CASE WHEN @isUnique = 1 THEN N'UNIQUE ' ELSE N'' END +
                        CASE WHEN @indexType = N'CLUSTERED' THEN N'CLUSTERED ' ELSE N'NONCLUSTERED ' END +
                        N'INDEX ' + QUOTENAME(@indexName) + N' ON ' +
                        QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' (' + @keyColumns + N')' +
                        CASE WHEN @includeColumns IS NOT NULL THEN N' INCLUDE (' + @includeColumns + N')' ELSE N'' END +
                        CASE WHEN @filter IS NOT NULL THEN N' WHERE ' + @filter ELSE N'' END + N';'
                );
            END;

            FETCH NEXT FROM index_cursor INTO @indexObjectId, @indexId, @indexName,
                @isPrimary, @isUniqueConstraint, @isUnique, @indexType, @filter;
        END;
        CLOSE index_cursor;
        DEALLOCATE index_cursor;

        DECLARE statement_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT drop_sql FROM #ForeignKeyDefinitions ORDER BY row_no;
        OPEN statement_cursor;
        FETCH NEXT FROM statement_cursor INTO @sql;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM statement_cursor INTO @sql;
        END;
        CLOSE statement_cursor;
        DEALLOCATE statement_cursor;

        DECLARE @childObjectId int;
        DECLARE @childColumn sysname;
        DECLARE @parentObjectId int;
        DECLARE fk_value_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT child_object_id, child_column, parent_object_id
            FROM #ForeignKeyColumns;
        OPEN fk_value_cursor;
        FETCH NEXT FROM fk_value_cursor INTO @childObjectId, @childColumn, @parentObjectId;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @schema = OBJECT_SCHEMA_NAME(@childObjectId);
            SET @table = OBJECT_NAME(@childObjectId);
            SET @sql = N'
                UPDATE child
                SET ' + QUOTENAME(@childColumn) + N' = CONVERT(varchar(40), map.new_id)
                FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' child
                INNER JOIN #IdMap map
                    ON map.parent_object_id = @parentObjectId
                   AND map.old_id = CONVERT(nvarchar(400), child.' + QUOTENAME(@childColumn) + N');';
            EXEC sys.sp_executesql @sql, N'@parentObjectId int', @parentObjectId;
            FETCH NEXT FROM fk_value_cursor INTO @childObjectId, @childColumn, @parentObjectId;
        END;
        CLOSE fk_value_cursor;
        DEALLOCATE fk_value_cursor;

        DECLARE @usersObjectId int = OBJECT_ID(N'dbo.users');
        DECLARE @referenceValuesObjectId int = OBJECT_ID(N'dbo.reference_values');
        DECLARE audit_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT c.object_id, c.schema_name, c.table_name, c.column_name
            FROM #ConversionColumns c
            WHERE c.column_name IN (N'created_by', N'updated_by');
        OPEN audit_cursor;
        FETCH NEXT FROM audit_cursor INTO @childObjectId, @schema, @table, @childColumn;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'
                UPDATE child
                SET ' + QUOTENAME(@childColumn) + N' = CONVERT(varchar(40), map.new_id)
                FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' child
                INNER JOIN #IdMap map
                    ON map.parent_object_id = @usersObjectId
                   AND map.old_id = CONVERT(nvarchar(400), child.' + QUOTENAME(@childColumn) + N');';
            EXEC sys.sp_executesql @sql, N'@usersObjectId int', @usersObjectId;
            FETCH NEXT FROM audit_cursor INTO @childObjectId, @schema, @table, @childColumn;
        END;
        CLOSE audit_cursor;
        DEALLOCATE audit_cursor;

        IF COL_LENGTH(N'dbo.users', N'lock_reason_id') IS NOT NULL
        BEGIN
            UPDATE target
            SET lock_reason_id = CONVERT(varchar(40), map.new_id)
            FROM dbo.users target
            INNER JOIN #IdMap map
                ON map.parent_object_id = @referenceValuesObjectId
               AND map.old_id = CONVERT(nvarchar(400), target.lock_reason_id);
        END;

        IF OBJECT_ID(N'dbo.audit_logs', N'U') IS NOT NULL
        BEGIN
            CREATE TABLE #AuditEntityTypes (entity_type varchar(100) NOT NULL PRIMARY KEY, table_name sysname NOT NULL);
            INSERT #AuditEntityTypes (entity_type, table_name) VALUES
                ('Company','companies'), ('Branch','branches'), ('Department','departments'),
                ('Position','positions'), ('JobGrade','job_grades'), ('Module','modules'),
                ('Role','roles'), ('User','users'), ('Employee','employees'),
                ('JobVacancy','job_vacancies'), ('JobApplication','job_applications'),
                ('JobOffer','job_offers'), ('OnboardingCase','onboarding_cases'),
                ('OnboardingTask','onboarding_tasks'), ('AppraisalCycle','appraisal_cycles'),
                ('AppraisalForm','appraisal_forms'), ('Appraisal','appraisals');

            DECLARE @entityType varchar(100);
            DECLARE @entityTable sysname;
            DECLARE entity_cursor CURSOR LOCAL FAST_FORWARD FOR
                SELECT entity_type, table_name FROM #AuditEntityTypes;
            OPEN entity_cursor;
            FETCH NEXT FROM entity_cursor INTO @entityType, @entityTable;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                SET @parentObjectId = OBJECT_ID(N'dbo.' + @entityTable);
                IF @parentObjectId IS NOT NULL
                BEGIN
                    UPDATE target
                    SET entity_id = CONVERT(varchar(40), map.new_id)
                    FROM dbo.audit_logs target
                    INNER JOIN #IdMap map
                        ON map.parent_object_id = @parentObjectId
                       AND
                       (
                           map.old_id = CONVERT(nvarchar(400), target.entity_id)
                           OR map.new_id = TRY_CONVERT(bigint,
                               SUBSTRING(CONVERT(nvarchar(400), target.entity_id),
                                         CHARINDEX('-', CONVERT(nvarchar(400), target.entity_id)) + 1, 400))
                       )
                    WHERE target.entity_type = @entityType;
                END;
                FETCH NEXT FROM entity_cursor INTO @entityType, @entityTable;
            END;
            CLOSE entity_cursor;
            DEALLOCATE entity_cursor;
        END;

        DECLARE pk_value_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT object_id, schema_name, table_name FROM #TargetTables ORDER BY object_id;
        OPEN pk_value_cursor;
        FETCH NEXT FROM pk_value_cursor INTO @objectId, @schema, @table;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'
                UPDATE target
                SET id = CONCAT(''~BIGINT:'', map.new_id)
                FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' target
                INNER JOIN #IdMap map
                    ON map.parent_object_id = @objectId
                   AND map.old_id = CONVERT(nvarchar(400), target.id);

                UPDATE target
                SET id = CONVERT(varchar(40), map.new_id)
                FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N' target
                INNER JOIN #IdMap map
                    ON map.parent_object_id = @objectId
                   AND target.id = CONCAT(''~BIGINT:'', map.new_id);';
            EXEC sys.sp_executesql @sql, N'@objectId int', @objectId;
            FETCH NEXT FROM pk_value_cursor INTO @objectId, @schema, @table;
        END;
        CLOSE pk_value_cursor;
        DEALLOCATE pk_value_cursor;

        DECLARE validation_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT schema_name, table_name, column_name FROM #ConversionColumns;
        OPEN validation_cursor;
        FETCH NEXT FROM validation_cursor INTO @schema, @table, @childColumn;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'
                IF EXISTS
                (
                    SELECT 1 FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) +
                    N' WHERE ' + QUOTENAME(@childColumn) + N' IS NOT NULL
                       AND TRY_CONVERT(bigint, ' + QUOTENAME(@childColumn) + N') IS NULL
                )
                    THROW 51010, ''Unmapped identifier remains in ' +
                        REPLACE(@schema + N'.' + @table + N'.' + @childColumn, N'''', N'''''') + N''', 1;';
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM validation_cursor INTO @schema, @table, @childColumn;
        END;
        CLOSE validation_cursor;
        DEALLOCATE validation_cursor;

        DECLARE dependency_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT drop_sql FROM #CheckDefinitions
            UNION ALL SELECT drop_sql FROM #DefaultDefinitions
            UNION ALL SELECT drop_sql FROM #IndexDefinitions;
        OPEN dependency_cursor;
        FETCH NEXT FROM dependency_cursor INTO @sql;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM dependency_cursor INTO @sql;
        END;
        CLOSE dependency_cursor;
        DEALLOCATE dependency_cursor;

        DECLARE alter_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT schema_name, table_name, column_name, is_nullable
            FROM #ConversionColumns
            ORDER BY object_id, column_id;
        DECLARE @isNullable bit;
        OPEN alter_cursor;
        FETCH NEXT FROM alter_cursor INTO @schema, @table, @childColumn, @isNullable;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sql = N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) +
                N' ALTER COLUMN ' + QUOTENAME(@childColumn) + N' bigint ' +
                CASE WHEN @isNullable = 1 THEN N'NULL;' ELSE N'NOT NULL;' END;
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM alter_cursor INTO @schema, @table, @childColumn, @isNullable;
        END;
        CLOSE alter_cursor;
        DEALLOCATE alter_cursor;

        DECLARE recreate_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT create_sql, 1 AS stage, row_no FROM #DefaultDefinitions
            UNION ALL SELECT create_sql, 2, row_no FROM #IndexDefinitions
            UNION ALL SELECT create_sql, 3, row_no FROM #CheckDefinitions
            UNION ALL SELECT create_sql, 4, row_no FROM #ForeignKeyDefinitions
            ORDER BY stage, row_no;
        OPEN recreate_cursor;
        FETCH NEXT FROM recreate_cursor INTO @sql, @objectId, @indexId;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            EXEC sys.sp_executesql @sql;
            FETCH NEXT FROM recreate_cursor INTO @sql, @objectId, @indexId;
        END;
        CLOSE recreate_cursor;
        DEALLOCATE recreate_cursor;

        DECLARE sequence_cursor CURSOR LOCAL FAST_FORWARD FOR
            SELECT schema_name, table_name FROM #TargetTables ORDER BY object_id;
        DECLARE @maximumId bigint;
        DECLARE @nextId bigint;
        DECLARE @sequenceName sysname;
        DECLARE @defaultName sysname;
        OPEN sequence_cursor;
        FETCH NEXT FROM sequence_cursor INTO @schema, @table;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            SET @sequenceName = N'seq_' + @table;
            IF LEN(@sequenceName) > 128 THROW 51011, 'Generated sequence name exceeds SQL Server limits.', 1;
            SET @sql = N'SELECT @maximumId = ISNULL(MAX(id), 0) FROM ' +
                QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N';';
            EXEC sys.sp_executesql @sql, N'@maximumId bigint OUTPUT', @maximumId OUTPUT;
            SET @nextId = @maximumId + 1;

            IF NOT EXISTS
            (
                SELECT 1 FROM sys.sequences
                WHERE schema_id = SCHEMA_ID(@schema) AND name = @sequenceName
            )
            BEGIN
                SET @sql = N'CREATE SEQUENCE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@sequenceName) +
                    N' AS bigint START WITH ' + CONVERT(nvarchar(30), @nextId) + N' INCREMENT BY 1;';
                EXEC sys.sp_executesql @sql;
            END
            ELSE
            BEGIN
                SET @sql = N'ALTER SEQUENCE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@sequenceName) +
                    N' RESTART WITH ' + CONVERT(nvarchar(30), @nextId) + N' INCREMENT BY 1;';
                EXEC sys.sp_executesql @sql;
            END;

            IF NOT EXISTS
            (
                SELECT 1
                FROM sys.columns c
                WHERE c.object_id = OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@table))
                  AND c.name = N'id' AND c.default_object_id <> 0
            )
            BEGIN
                SET @defaultName = LEFT(N'DF_' + @table + N'_id', 128);
                SET @sql = N'ALTER TABLE ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) +
                    N' ADD CONSTRAINT ' + QUOTENAME(@defaultName) + N' DEFAULT ' +
                    N'(NEXT VALUE FOR ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@sequenceName) +
                    N') FOR [id];';
                EXEC sys.sp_executesql @sql;
            END;

            FETCH NEXT FROM sequence_cursor INTO @schema, @table;
        END;
        CLOSE sequence_cursor;
        DEALLOCATE sequence_cursor;
    END;

    IF OBJECT_ID(N'dbo.business_number_counters', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.business_number_counters
        (
            counter_type          varchar(30)  NOT NULL,
            company_id           bigint       NULL,
            prefix               varchar(30)  NOT NULL,
            counter_year         smallint     NULL,
            position_abbreviation varchar(30) NULL,
            last_value           bigint       NOT NULL,
            updated_at           datetimeoffset NOT NULL
                CONSTRAINT DF_business_number_counters_updated_at DEFAULT SYSDATETIMEOFFSET(),
            scope_key AS
            (
                CONCAT(counter_type, '|', COALESCE(CONVERT(varchar(30), company_id), ''), '|',
                       prefix, '|', COALESCE(CONVERT(varchar(4), counter_year), ''), '|',
                       COALESCE(position_abbreviation, ''))
            ) PERSISTED,
            CONSTRAINT PK_business_number_counters PRIMARY KEY (scope_key),
            CONSTRAINT CK_business_number_counters_value CHECK (last_value >= 0)
        );
    END;

    IF OBJECT_ID(N'dbo.employees', N'U') IS NOT NULL
    BEGIN
        UPDATE dbo.employees
        SET employee_no = LEFT(employee_no, PATINDEX('%[0-9]%', employee_no + '0') - 1) +
                          CONVERT(varchar(30), TRY_CONVERT(bigint,
                              SUBSTRING(employee_no, PATINDEX('%[0-9]%', employee_no + '0'), 50)))
        WHERE employee_no LIKE '%[0-9]'
          AND TRY_CONVERT(bigint, SUBSTRING(employee_no, PATINDEX('%[0-9]%', employee_no + '0'), 50)) IS NOT NULL;

        MERGE dbo.business_number_counters WITH (HOLDLOCK) AS target
        USING
        (
            SELECT N'EMPLOYEE_NO' counter_type, e.company_id, c.company_code prefix,
                   CONVERT(smallint, NULL) counter_year, CONVERT(varchar(30), NULL) position_abbreviation,
                   MAX(TRY_CONVERT(bigint, SUBSTRING(e.employee_no, PATINDEX('%[0-9]%', e.employee_no + '0'), 50))) last_value
            FROM dbo.employees e
            INNER JOIN dbo.companies c ON c.id = e.company_id
            GROUP BY e.company_id, c.company_code
        ) source
        ON target.counter_type = source.counter_type
           AND target.company_id = source.company_id
           AND target.prefix = source.prefix
           AND target.counter_year IS NULL
           AND target.position_abbreviation IS NULL
        WHEN MATCHED THEN UPDATE SET last_value = source.last_value, updated_at = SYSDATETIMEOFFSET()
        WHEN NOT MATCHED THEN INSERT
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
            VALUES (source.counter_type, source.company_id, source.prefix, NULL, NULL, source.last_value);
    END;

    IF OBJECT_ID(N'dbo.job_applications', N'U') IS NOT NULL
    BEGIN
        UPDATE dbo.job_applications
        SET application_no = LEFT(application_no, LEN(application_no) - CHARINDEX('-', REVERSE(application_no))) + '-' +
            CONVERT(varchar(30), TRY_CONVERT(bigint, RIGHT(application_no, CHARINDEX('-', REVERSE(application_no)) - 1)))
        WHERE CHARINDEX('-', REVERSE(application_no)) > 0
          AND TRY_CONVERT(bigint, RIGHT(application_no, CHARINDEX('-', REVERSE(application_no)) - 1)) IS NOT NULL;

        MERGE dbo.business_number_counters WITH (HOLDLOCK) AS target
        USING
        (
            SELECT N'APPLICATION_NO' counter_type, CONVERT(bigint, NULL) company_id,
                   PARSENAME(REPLACE(application_no, '-', '.'), 3) prefix,
                   TRY_CONVERT(smallint, PARSENAME(REPLACE(application_no, '-', '.'), 2)) counter_year,
                   CONVERT(varchar(30), NULL) position_abbreviation,
                   MAX(TRY_CONVERT(bigint, PARSENAME(REPLACE(application_no, '-', '.'), 1))) last_value
            FROM dbo.job_applications
            GROUP BY PARSENAME(REPLACE(application_no, '-', '.'), 3),
                     TRY_CONVERT(smallint, PARSENAME(REPLACE(application_no, '-', '.'), 2))
        ) source
        ON target.counter_type = source.counter_type
           AND target.company_id IS NULL
           AND target.prefix = source.prefix
           AND target.counter_year = source.counter_year
           AND target.position_abbreviation IS NULL
        WHEN MATCHED THEN UPDATE SET last_value = source.last_value, updated_at = SYSDATETIMEOFFSET()
        WHEN NOT MATCHED THEN INSERT
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
            VALUES (source.counter_type, NULL, source.prefix, source.counter_year, NULL, source.last_value);
    END;

    IF OBJECT_ID(N'dbo.job_offers', N'U') IS NOT NULL
    BEGIN
        UPDATE dbo.job_offers
        SET offer_no = LEFT(offer_no, LEN(offer_no) - CHARINDEX('-', REVERSE(offer_no))) + '-' +
            CONVERT(varchar(30), TRY_CONVERT(bigint, RIGHT(offer_no, CHARINDEX('-', REVERSE(offer_no)) - 1)))
        WHERE CHARINDEX('-', REVERSE(offer_no)) > 0
          AND TRY_CONVERT(bigint, RIGHT(offer_no, CHARINDEX('-', REVERSE(offer_no)) - 1)) IS NOT NULL;

        MERGE dbo.business_number_counters WITH (HOLDLOCK) AS target
        USING
        (
            SELECT N'OFFER_NO' counter_type, CONVERT(bigint, NULL) company_id,
                   PARSENAME(REPLACE(offer_no, '-', '.'), 3) prefix,
                   TRY_CONVERT(smallint, PARSENAME(REPLACE(offer_no, '-', '.'), 2)) counter_year,
                   CONVERT(varchar(30), NULL) position_abbreviation,
                   MAX(TRY_CONVERT(bigint, PARSENAME(REPLACE(offer_no, '-', '.'), 1))) last_value
            FROM dbo.job_offers
            GROUP BY PARSENAME(REPLACE(offer_no, '-', '.'), 3),
                     TRY_CONVERT(smallint, PARSENAME(REPLACE(offer_no, '-', '.'), 2))
        ) source
        ON target.counter_type = source.counter_type
           AND target.company_id IS NULL
           AND target.prefix = source.prefix
           AND target.counter_year = source.counter_year
           AND target.position_abbreviation IS NULL
        WHEN MATCHED THEN UPDATE SET last_value = source.last_value, updated_at = SYSDATETIMEOFFSET()
        WHEN NOT MATCHED THEN INSERT
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
            VALUES (source.counter_type, NULL, source.prefix, source.counter_year, NULL, source.last_value);
    END;

    IF OBJECT_ID(N'dbo.onboarding_cases', N'U') IS NOT NULL
    BEGIN
        UPDATE dbo.onboarding_cases
        SET onboarding_no = LEFT(onboarding_no, LEN(onboarding_no) - CHARINDEX('-', REVERSE(onboarding_no))) + '-' +
            CONVERT(varchar(30), TRY_CONVERT(bigint, RIGHT(onboarding_no, CHARINDEX('-', REVERSE(onboarding_no)) - 1)))
        WHERE CHARINDEX('-', REVERSE(onboarding_no)) > 0
          AND TRY_CONVERT(bigint, RIGHT(onboarding_no, CHARINDEX('-', REVERSE(onboarding_no)) - 1)) IS NOT NULL;

        MERGE dbo.business_number_counters WITH (HOLDLOCK) AS target
        USING
        (
            SELECT N'ONBOARDING_NO' counter_type, CONVERT(bigint, NULL) company_id,
                   PARSENAME(REPLACE(onboarding_no, '-', '.'), 3) prefix,
                   TRY_CONVERT(smallint, PARSENAME(REPLACE(onboarding_no, '-', '.'), 2)) counter_year,
                   CONVERT(varchar(30), NULL) position_abbreviation,
                   MAX(TRY_CONVERT(bigint, PARSENAME(REPLACE(onboarding_no, '-', '.'), 1))) last_value
            FROM dbo.onboarding_cases
            GROUP BY PARSENAME(REPLACE(onboarding_no, '-', '.'), 3),
                     TRY_CONVERT(smallint, PARSENAME(REPLACE(onboarding_no, '-', '.'), 2))
        ) source
        ON target.counter_type = source.counter_type
           AND target.company_id IS NULL
           AND target.prefix = source.prefix
           AND target.counter_year = source.counter_year
           AND target.position_abbreviation IS NULL
        WHEN MATCHED THEN UPDATE SET last_value = source.last_value, updated_at = SYSDATETIMEOFFSET()
        WHEN NOT MATCHED THEN INSERT
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
            VALUES (source.counter_type, NULL, source.prefix, source.counter_year, NULL, source.last_value);
    END;

    IF OBJECT_ID(N'dbo.job_vacancies', N'U') IS NOT NULL
    BEGIN
        UPDATE dbo.job_vacancies
        SET vacancy_code = LEFT(vacancy_code, LEN(vacancy_code) - CHARINDEX('-', REVERSE(vacancy_code))) + '-' +
            CONVERT(varchar(30), TRY_CONVERT(bigint, RIGHT(vacancy_code, CHARINDEX('-', REVERSE(vacancy_code)) - 1)))
        WHERE CHARINDEX('-', REVERSE(vacancy_code)) > 0
          AND TRY_CONVERT(bigint, RIGHT(vacancy_code, CHARINDEX('-', REVERSE(vacancy_code)) - 1)) IS NOT NULL;

        MERGE dbo.business_number_counters WITH (HOLDLOCK) AS target
        USING
        (
            SELECT N'VACANCY_CODE' counter_type, CONVERT(bigint, NULL) company_id,
                   PARSENAME(REPLACE(vacancy_code, '-', '.'), 3) prefix,
                   CONVERT(smallint, NULL) counter_year,
                   PARSENAME(REPLACE(vacancy_code, '-', '.'), 2) position_abbreviation,
                   MAX(TRY_CONVERT(bigint, PARSENAME(REPLACE(vacancy_code, '-', '.'), 1))) last_value
            FROM dbo.job_vacancies
            GROUP BY PARSENAME(REPLACE(vacancy_code, '-', '.'), 3),
                     PARSENAME(REPLACE(vacancy_code, '-', '.'), 2)
        ) source
        ON target.counter_type = source.counter_type
           AND target.company_id IS NULL
           AND target.prefix = source.prefix
           AND target.counter_year IS NULL
           AND target.position_abbreviation = source.position_abbreviation
        WHEN MATCHED THEN UPDATE SET last_value = source.last_value, updated_at = SYSDATETIMEOFFSET()
        WHEN NOT MATCHED THEN INSERT
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
            VALUES (source.counter_type, NULL, source.prefix, NULL, source.position_abbreviation, source.last_value);
    END;

    IF OBJECT_ID(N'dbo.sp_next_hrms_business_number', N'P') IS NOT NULL
        DROP PROCEDURE dbo.sp_next_hrms_business_number;

    IF OBJECT_ID(N'dbo.seq_hrms_user', N'SO') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_id = OBJECT_ID(N'dbo.seq_hrms_user'))
        DROP SEQUENCE dbo.seq_hrms_user;
    IF OBJECT_ID(N'dbo.seq_hrms_role', N'SO') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_id = OBJECT_ID(N'dbo.seq_hrms_role'))
        DROP SEQUENCE dbo.seq_hrms_role;
    IF OBJECT_ID(N'dbo.seq_hrms_user_role', N'SO') IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM sys.sql_expression_dependencies WHERE referenced_id = OBJECT_ID(N'dbo.seq_hrms_user_role'))
        DROP SEQUENCE dbo.seq_hrms_user_role;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

CREATE PROCEDURE dbo.sp_next_hrms_business_number
    @counter_type varchar(30),
    @company_id bigint = NULL,
    @prefix varchar(30),
    @counter_year smallint = NULL,
    @position_abbreviation varchar(30) = NULL,
    @generated_number varchar(100) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @counter_type NOT IN ('EMPLOYEE_NO','APPLICATION_NO','OFFER_NO','ONBOARDING_NO','VACANCY_CODE')
        THROW 51020, 'Unsupported HRMS business-number counter.', 1;

    BEGIN TRANSACTION;

    DECLARE @last_value bigint;
    SELECT @last_value = last_value
    FROM dbo.business_number_counters WITH (UPDLOCK, HOLDLOCK)
    WHERE counter_type = @counter_type
      AND ISNULL(company_id, -1) = ISNULL(@company_id, -1)
      AND prefix = @prefix
      AND ISNULL(counter_year, -1) = ISNULL(@counter_year, -1)
      AND ISNULL(position_abbreviation, '') = ISNULL(@position_abbreviation, '');

    IF @last_value IS NULL
    BEGIN
        SET @last_value = 1;
        INSERT dbo.business_number_counters
            (counter_type, company_id, prefix, counter_year, position_abbreviation, last_value)
        VALUES
            (@counter_type, @company_id, @prefix, @counter_year, @position_abbreviation, @last_value);
    END
    ELSE
    BEGIN
        SET @last_value += 1;
        UPDATE dbo.business_number_counters
        SET last_value = @last_value, updated_at = SYSDATETIMEOFFSET()
        WHERE counter_type = @counter_type
          AND ISNULL(company_id, -1) = ISNULL(@company_id, -1)
          AND prefix = @prefix
          AND ISNULL(counter_year, -1) = ISNULL(@counter_year, -1)
          AND ISNULL(position_abbreviation, '') = ISNULL(@position_abbreviation, '');
    END;

    SET @generated_number =
        CASE @counter_type
            WHEN 'EMPLOYEE_NO' THEN @prefix + CONVERT(varchar(30), @last_value)
            WHEN 'VACANCY_CODE' THEN @prefix + '-' + @position_abbreviation + '-' + CONVERT(varchar(30), @last_value)
            ELSE @prefix + '-' + CONVERT(varchar(4), @counter_year) + '-' + CONVERT(varchar(30), @last_value)
        END;

    COMMIT TRANSACTION;
END;
GO
