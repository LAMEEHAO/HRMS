-- General allowances and deductions: defined once, applied to every covered employee.
-- SQL Server. Safe to run more than once. Run it before deploying the matching code.
--
-- Payroll still reads dbo.EmployeeAllowance / dbo.EmployeeDeduction, so the payroll calculation is
-- unchanged. Each covered employee gets one row there that points back to the general item
-- (GeneralPayrollItemID); editing the general item rewrites those rows.
IF OBJECT_ID(N'dbo.GeneralPayrollItems', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.GeneralPayrollItems (
            Id            INT             IDENTITY (1, 1) NOT NULL CONSTRAINT PK_GeneralPayrollItems PRIMARY KEY,
            CompanyId     BIGINT          NOT NULL,
            ItemType      NVARCHAR (20)   NOT NULL,
            Name          NVARCHAR (100)  NOT NULL,
            Amount        DECIMAL (18, 2) NOT NULL,
            Frequency     NVARCHAR (20)   CONSTRAINT DF_GeneralPayrollItems_Frequency DEFAULT (N'Monthly') NOT NULL,
            EffectiveFrom DATE            NOT NULL,
            EffectiveTo   DATE            NULL,
            IsTaxable     BIT             CONSTRAINT DF_GeneralPayrollItems_IsTaxable DEFAULT (0) NOT NULL,
            Reason        NVARCHAR (500)  NULL,
            Scope         NVARCHAR (20)   CONSTRAINT DF_GeneralPayrollItems_Scope DEFAULT (N'All') NOT NULL,
            DepartmentIds NVARCHAR (500)  NULL,
            IsActive      BIT             CONSTRAINT DF_GeneralPayrollItems_IsActive DEFAULT (1) NOT NULL,
            CreatedAt     DATETIME2       CONSTRAINT DF_GeneralPayrollItems_CreatedAt DEFAULT (SYSUTCDATETIME()) NOT NULL,
            CreatedBy     NVARCHAR (100)  NULL,
            UpdatedAt     DATETIME2       NULL,
            UpdatedBy     NVARCHAR (100)  NULL,
            CONSTRAINT CK_GeneralPayrollItems_ItemType CHECK (ItemType IN (N'Allowance', N'Deduction')),
            CONSTRAINT CK_GeneralPayrollItems_Scope CHECK (Scope IN (N'All', N'Departments'))
        );
        CREATE INDEX IX_GeneralPayrollItems_Company_Active
            ON dbo.GeneralPayrollItems(CompanyId, IsActive);
    END

IF COL_LENGTH(N'dbo.EmployeeAllowance', N'GeneralPayrollItemID') IS NULL
    ALTER TABLE dbo.EmployeeAllowance
        ADD GeneralPayrollItemID INT NULL;

IF COL_LENGTH(N'dbo.EmployeeDeduction', N'GeneralPayrollItemID') IS NULL
    ALTER TABLE dbo.EmployeeDeduction
        ADD GeneralPayrollItemID INT NULL;

GO

IF NOT EXISTS (SELECT 1
               FROM   sys.foreign_keys
               WHERE  name = N'FK_EmployeeAllowance_GeneralPayrollItems')
    ALTER TABLE dbo.EmployeeAllowance
        ADD CONSTRAINT FK_EmployeeAllowance_GeneralPayrollItems FOREIGN KEY (GeneralPayrollItemID) REFERENCES dbo.GeneralPayrollItems (Id);

IF NOT EXISTS (SELECT 1
               FROM   sys.foreign_keys
               WHERE  name = N'FK_EmployeeDeduction_GeneralPayrollItems')
    ALTER TABLE dbo.EmployeeDeduction
        ADD CONSTRAINT FK_EmployeeDeduction_GeneralPayrollItems FOREIGN KEY (GeneralPayrollItemID) REFERENCES dbo.GeneralPayrollItems (Id);

IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = N'IX_EmployeeAllowance_GeneralPayrollItemID')
    CREATE INDEX IX_EmployeeAllowance_GeneralPayrollItemID
        ON dbo.EmployeeAllowance(GeneralPayrollItemID) WHERE GeneralPayrollItemID IS NOT NULL;

IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = N'IX_EmployeeDeduction_GeneralPayrollItemID')
    CREATE INDEX IX_EmployeeDeduction_GeneralPayrollItemID
        ON dbo.EmployeeDeduction(GeneralPayrollItemID) WHERE GeneralPayrollItemID IS NOT NULL;