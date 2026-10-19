-- =====================================================================
-- 106_VerifyLeaveTypeNameUniquePerCompany.sql
-- Verifies 105_LeaveTypeNameUniquePerCompany.sql. Read-only.
-- =====================================================================
SET NOCOUNT ON;
GO

IF OBJECT_ID(N'dbo.LeaveTypes', N'U') IS NULL
    THROW 56101, 'dbo.LeaveTypes table is missing.', 1;

IF EXISTS (
    SELECT 1 FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.LeaveTypes')
      AND i.is_unique = 1 AND i.is_primary_key = 0
      AND i.name <> N'UX_LeaveTypes_CompanyId_Name'
      AND 1 = (SELECT COUNT(*) FROM sys.index_columns ic
               WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0)
      AND EXISTS (SELECT 1 FROM sys.index_columns ic
                  JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                  WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND c.name = N'Name'))
    THROW 56102, 'A name-only unique index still exists on dbo.LeaveTypes.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.LeaveTypes') AND name = N'UX_LeaveTypes_CompanyId_Name' AND is_unique = 1)
    THROW 56103, 'UX_LeaveTypes_CompanyId_Name is missing (duplicates inside one company?).', 1;

PRINT 'Leave type names are unique per company.';
GO