SET XACT_ABORT ON;

-- Carry the old "employee confirmed" state forward as a freeze, then clear it on open runs.
UPDATE i
SET    IsManuallyAdjusted = 1
FROM   dbo.PayrollItems AS i
       INNER JOIN
       dbo.PayrollRuns AS r
       ON r.PayrollRunID = i.PayrollRunId
WHERE  i.EmployeeConfirmed = 1
       AND r.Status IN ('Calculated', 'Validated', 'Approved')
       AND COL_LENGTH('dbo.PayrollItems', 'IsManuallyAdjusted') IS NOT NULL;

-- (run once the column exists; if this fails on first run, execute the ALTER below first, then re-run the script)
IF COL_LENGTH('dbo.PayrollItems', 'IsManuallyAdjusted') IS NULL
    ALTER TABLE dbo.PayrollItems
        ADD IsManuallyAdjusted BIT DEFAULT (0) NOT NULL;

IF OBJECT_ID('dbo.EmployeeEpfSettings', 'U') IS NULL
    CREATE TABLE dbo.EmployeeEpfSettings (
        Id                   INT             IDENTITY PRIMARY KEY,
        EmployeeId           BIGINT          NOT NULL,
        IsExempt             BIT             DEFAULT (0) NOT NULL,
        IsMalaysianOrPr      BIT             DEFAULT (1) NOT NULL,
        AgeUnder60           BIT             DEFAULT (1) NOT NULL,
        EmployeeRateOverride DECIMAL (18, 6) NULL,
        EmployerRateOverride DECIMAL (18, 6) NULL,
        EffectiveFrom        DATE            NOT NULL,
        EffectiveTo          DATE            NULL,
        Remarks              NVARCHAR (500)  NULL,
        CreatedBy            NVARCHAR (450)  NULL,
        CreatedAt            DATETIME2       NOT NULL
    );

IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = 'IX_EmployeeEpfSettings_Employee')
    CREATE INDEX IX_EmployeeEpfSettings_Employee
        ON dbo.EmployeeEpfSettings(EmployeeId, EffectiveFrom);

IF COL_LENGTH('dbo.CompanyShifts', 'BranchId') IS NULL
    ALTER TABLE dbo.CompanyShifts
        ADD BranchId BIGINT NULL;

IF COL_LENGTH('dbo.CompanyWorkingDays', 'BranchId') IS NULL
    BEGIN
        ALTER TABLE dbo.CompanyWorkingDays
            ADD BranchId BIGINT NULL;
        DECLARE @sql AS NVARCHAR (MAX) = N'';
        SELECT @sql += N'ALTER TABLE dbo.CompanyWorkingDays DROP CONSTRAINT ' + QUOTENAME(name) + N';'
        FROM   sys.key_constraints
        WHERE  parent_object_id = OBJECT_ID('dbo.CompanyWorkingDays')
               AND type = 'UQ';
        SELECT @sql += N'DROP INDEX ' + QUOTENAME(i.name) + N' ON dbo.CompanyWorkingDays;'
        FROM   sys.indexes AS i
        WHERE  i.object_id = OBJECT_ID('dbo.CompanyWorkingDays')
               AND i.is_unique = 1
               AND i.is_primary_key = 0
               AND i.is_unique_constraint = 0;
        EXECUTE sp_executesql @sql;
        EXECUTE sp_executesql N'CREATE UNIQUE INDEX UX_CompanyWorkingDays_Default ON dbo.CompanyWorkingDays(CompanyId, DayOfWeek) WHERE BranchId IS NULL;
                      CREATE UNIQUE INDEX UX_CompanyWorkingDays_Branch ON dbo.CompanyWorkingDays(CompanyId, BranchId, DayOfWeek) WHERE BranchId IS NOT NULL;';
    END