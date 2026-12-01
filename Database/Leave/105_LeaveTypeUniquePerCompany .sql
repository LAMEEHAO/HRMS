-- =====================================================================
-- 105_LeaveTypeNameUniquePerCompany.sql
--
-- Leave types are company specific. The original e-Leave schema (005) put a
-- UNIQUE index on LeaveTypes(Name) alone, so two companies could not both
-- have e.g. "Annual Leave" - the second insert failed with a duplicate-key
-- error even though the application already checks names per company.
--
-- This script:
--   1. Drops every unique index / unique constraint on LeaveTypes that covers
--      only [Name] (IX_LeaveTypes_Name and any equivalent).
--   2. Creates UX_LeaveTypes_CompanyId_Name on (CompanyId, Name), so a name
--      must be unique within a company but can repeat across companies.
-- Idempotent: safe to run more than once. Never deletes data. If one company
-- already has two leave types with the same name, step 2 is skipped with a
-- warning (clean up the duplicates, then re-run).
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.LeaveTypes', N'CompanyId') IS NOT NULL
BEGIN
    -- 1. Drop name-only unique indexes / constraints.
    DECLARE @sql NVARCHAR(MAX) = N'';

    SELECT @sql += CASE
        WHEN i.is_unique_constraint = 1
            THEN N'ALTER TABLE dbo.LeaveTypes DROP CONSTRAINT ' + QUOTENAME(i.name) + N';' + CHAR(10)
        ELSE N'DROP INDEX ' + QUOTENAME(i.name) + N' ON dbo.LeaveTypes;' + CHAR(10)
    END
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.LeaveTypes')
      AND i.is_unique = 1
      AND i.is_primary_key = 0
      AND i.name <> N'UX_LeaveTypes_CompanyId_Name'
      AND 1 = (SELECT COUNT(*) FROM sys.index_columns ic
               WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0)
      AND EXISTS (SELECT 1 FROM sys.index_columns ic
                  JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND c.name = N'Name');

    IF LEN(@sql) > 0
        EXEC sys.sp_executesql @sql;

    -- 2. Unique per company.
    IF NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE object_id = OBJECT_ID(N'dbo.LeaveTypes') AND name = N'UX_LeaveTypes_CompanyId_Name')
    BEGIN
        IF EXISTS (SELECT 1 FROM dbo.LeaveTypes GROUP BY CompanyId, Name HAVING COUNT(*) > 1)
            PRINT 'WARNING: duplicate leave type names exist inside one company; UX_LeaveTypes_CompanyId_Name was not created. Fix the duplicates and re-run.';
        ELSE
            CREATE UNIQUE INDEX UX_LeaveTypes_CompanyId_Name ON dbo.LeaveTypes (CompanyId, Name);
    END;
END;
GO