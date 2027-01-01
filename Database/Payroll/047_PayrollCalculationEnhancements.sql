-- =====================================================================
-- 047_PayrollCalculationEnhancements.sql
-- Payroll inputs + unpaid leave / overtime calculation support.
-- Run after 001/002, 005 and 006 payroll/leave scripts.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- PayrollSetup: statutory incomplete-month mode for unpaid leave.
IF ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'PersonalPayrollSchemaOnly')), 0) = 0
    AND COL_LENGTH(N'dbo.PayrollSetup', N'UnpaidLeaveBasis') IS NOT NULL
BEGIN
    UPDATE dbo.PayrollSetup
    SET UnpaidLeaveBasis = N'StatutoryIncompleteMonth'
    WHERE UnpaidLeaveBasis IS NULL OR UnpaidLeaveBasis = N'CalendarDays';
END;
GO

-- Employee salary history used by Payroll Run.
IF OBJECT_ID(N'dbo.EmployeeSalary', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeSalary
    (
        EmployeeSalaryID INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        EmployeeID BIGINT NOT NULL,
        BasicSalary DECIMAL(18,2) NOT NULL DEFAULT(0),
        EffectiveFrom DATETIME2 NOT NULL,
        EffectiveTo DATETIME2 NULL,
        IsActive BIT NOT NULL DEFAULT(1),
        CreatedAt DATETIME2 NOT NULL DEFAULT(SYSUTCDATETIME()),
        CreatedBy NVARCHAR(100) NULL,
        UpdatedAt DATETIME2 NULL,
        UpdatedBy NVARCHAR(100) NULL,
        CONSTRAINT FK_EmployeeSalary_Employees FOREIGN KEY(EmployeeID)
            REFERENCES dbo.employees(id)
    );
    CREATE INDEX IX_EmployeeSalary_Employee_Effective
        ON dbo.EmployeeSalary(EmployeeID, EffectiveFrom, EffectiveTo, IsActive);
END;
GO

IF OBJECT_ID(N'dbo.EmployeeAllowance', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeAllowance
    (
        EmployeeAllowanceID INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        EmployeeID BIGINT NOT NULL,
        AllowanceName NVARCHAR(100) NOT NULL,
        Amount DECIMAL(18,2) NOT NULL DEFAULT(0),
        Frequency NVARCHAR(20) NOT NULL DEFAULT(N'Monthly'),
        EffectiveFrom DATETIME2 NOT NULL,
        EffectiveTo DATETIME2 NULL,
        IsActive BIT NOT NULL DEFAULT(1),
        IsTaxable BIT NOT NULL DEFAULT(1),
        Reason NVARCHAR(500) NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT(SYSUTCDATETIME()),
        CreatedBy NVARCHAR(100) NULL,
        UpdatedAt DATETIME2 NULL,
        UpdatedBy NVARCHAR(100) NULL,
        CONSTRAINT FK_EmployeeAllowance_Employees FOREIGN KEY(EmployeeID)
            REFERENCES dbo.employees(id)
    );
    CREATE INDEX IX_EmployeeAllowance_Employee_Effective
        ON dbo.EmployeeAllowance(EmployeeID, EffectiveFrom, EffectiveTo, IsActive);
END;
GO

IF OBJECT_ID(N'dbo.EmployeeDeduction', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeDeduction
    (
        EmployeeDeductionID INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        EmployeeID BIGINT NOT NULL,
        DeductionName NVARCHAR(150) NOT NULL,
        Amount DECIMAL(18,2) NOT NULL DEFAULT(0),
        Frequency NVARCHAR(30) NOT NULL DEFAULT(N'Monthly'),
        EffectiveFrom DATETIME2 NOT NULL DEFAULT(SYSUTCDATETIME()),
        EffectiveTo DATETIME2 NULL,
        IsActive BIT NOT NULL DEFAULT(1),
        Reason NVARCHAR(500) NULL,
        CreatedBy NVARCHAR(100) NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT(SYSUTCDATETIME()),
        UpdatedBy NVARCHAR(100) NULL,
        UpdatedAt DATETIME2 NULL,
        CONSTRAINT FK_EmployeeDeduction_Employees FOREIGN KEY(EmployeeID)
            REFERENCES dbo.employees(id)
    );
    CREATE INDEX IX_EmployeeDeduction_Employee_Effective
        ON dbo.EmployeeDeduction(EmployeeID, EffectiveFrom, EffectiveTo, IsActive);
END;
GO

IF OBJECT_ID(N'dbo.EmployeeOvertimePay', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeOvertimePay
    (
        EmployeeOvertimeID INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        EmployeeID BIGINT NOT NULL,
        PayrollRunID INT NULL,
        OvertimeType NVARCHAR(50) NULL DEFAULT(N'Normal'),
        OvertimeDate DATETIME2 NOT NULL,
        Hours DECIMAL(10,2) NOT NULL DEFAULT(0),
        RateMultiplier DECIMAL(5,2) NOT NULL DEFAULT(1.50),
        HourlyRate DECIMAL(18,2) NOT NULL DEFAULT(0),
        Amount DECIMAL(18,2) NOT NULL DEFAULT(0),
        Status NVARCHAR(30) NOT NULL DEFAULT(N'Pending'),
        Reason NVARCHAR(MAX) NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT(SYSUTCDATETIME()),
        CreatedBy NVARCHAR(450) NULL,
        ApprovedAt DATETIME2 NULL,
        ApprovedBy NVARCHAR(450) NULL,
        CONSTRAINT FK_EmployeeOvertimePay_Employees FOREIGN KEY(EmployeeID)
            REFERENCES dbo.employees(id),
        CONSTRAINT FK_EmployeeOvertimePay_PayrollRuns FOREIGN KEY(PayrollRunID)
            REFERENCES dbo.PayrollRuns(PayrollRunID)
    );
    CREATE INDEX IX_EmployeeOvertimePay_Employee_Date_Status
        ON dbo.EmployeeOvertimePay(EmployeeID, OvertimeDate, Status, PayrollRunID);
END;
GO

-- Payroll snapshots: keep the reason for an unpaid-leave deduction visible.
IF OBJECT_ID(N'dbo.PayrollItems', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.PayrollItems', N'UnpaidLeaveDays') IS NULL
        ALTER TABLE dbo.PayrollItems ADD UnpaidLeaveDays DECIMAL(18,2) NOT NULL CONSTRAINT DF_PayrollItems_UnpaidLeaveDays DEFAULT(0);

    IF COL_LENGTH(N'dbo.PayrollItems', N'UnpaidLeaveDeduction') IS NULL
        ALTER TABLE dbo.PayrollItems ADD UnpaidLeaveDeduction DECIMAL(18,2) NOT NULL CONSTRAINT DF_PayrollItems_UnpaidLeaveDeduction DEFAULT(0);
END;
GO

IF OBJECT_ID(N'dbo.Payslips', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.Payslips', N'UnpaidLeaveDays') IS NULL
        ALTER TABLE dbo.Payslips ADD UnpaidLeaveDays DECIMAL(18,2) NULL;

    IF COL_LENGTH(N'dbo.Payslips', N'UnpaidLeaveDeduction') IS NULL
        ALTER TABLE dbo.Payslips ADD UnpaidLeaveDeduction DECIMAL(18,2) NULL;

    IF COL_LENGTH(N'dbo.Payslips', N'EIS_Deduction') IS NULL
        ALTER TABLE dbo.Payslips ADD EIS_Deduction DECIMAL(18,2) NULL;
END;
GO
