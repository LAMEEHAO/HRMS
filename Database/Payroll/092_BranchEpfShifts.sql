SET XACT_ABORT ON;

IF COL_LENGTH('dbo.PayrollItems', 'IsManuallyAdjusted') IS NULL
    ALTER TABLE dbo.PayrollItems
        ADD IsManuallyAdjusted BIT DEFAULT (0) NOT NULL;
GO

-- Preserve the legacy confirmed state as a freeze; compile only after the column exists.
UPDATE i
SET    IsManuallyAdjusted = 1
FROM   dbo.PayrollItems AS i
       INNER JOIN
       dbo.PayrollRuns AS r
       ON r.PayrollRunID = i.PayrollRunId
WHERE  ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'PersonalPayrollSchemaOnly')), 0) = 0
       AND i.EmployeeConfirmed = 1
       AND r.Status IN ('Calculated', 'Validated', 'Approved');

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
    ALTER TABLE dbo.CompanyWorkingDays ADD BranchId BIGINT NULL;
-- Calendar index changes are exclusively handled by 092_CompanyCalendarShifts.sql.
