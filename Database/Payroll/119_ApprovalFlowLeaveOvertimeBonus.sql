-- =====================================================================
-- 119_ApprovalFlowLeaveOvertimeBonus.sql
-- Connects Leave, Overtime and Bonus to the multi-level approval engine and makes approved
-- bonuses payable through payroll.
--
-- The approval engine tables (109_MultilevalApproval.sql) are generic - ProcessCode is free text -
-- so the new processes LEAVE, OVERTIME and BONUS need no engine change. This script adds only:
--   * dbo.EmployeeBonuses  - the table behind Payroll > Bonuses. No earlier script creates it, so a
--                            database built from these scripts would fail on that page.
--   * dbo.Payslips.Bonus   - lets the payslip show the bonus it paid.
-- Idempotent: safe to run more than once. Never deletes data.
-- Run after 006_PayrollModuleSchema.sql and 109_MultilevalApproval.sql.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.EmployeeBonuses', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeBonuses
    (
        Id              BIGINT         IDENTITY(1,1) NOT NULL PRIMARY KEY,
        CompanyId       BIGINT         NOT NULL,
        EmployeeId      BIGINT         NOT NULL,
        PayPeriod       NVARCHAR(7)    NOT NULL,                 -- yyyy-MM
        BonusType       NVARCHAR(100)  NOT NULL CONSTRAINT DF_EmployeeBonuses_BonusType DEFAULT (N'Year-End Bonus'),
        Amount          DECIMAL(18,2)  NOT NULL,
        Status          NVARCHAR(30)   NOT NULL CONSTRAINT DF_EmployeeBonuses_Status DEFAULT (N'Draft'),
                                                                 -- Draft, PendingApproval, Approved, Rejected, Paid
        Reason          NVARCHAR(500)  NULL,
        CreatedBy       NVARCHAR(450)  NULL,
        CreatedAt       DATETIME2      NOT NULL CONSTRAINT DF_EmployeeBonuses_CreatedAt DEFAULT (SYSUTCDATETIME()),
        ApprovedBy      NVARCHAR(450)  NULL,
        ApprovedAt      DATETIME2      NULL,
        RejectedBy      NVARCHAR(450)  NULL,
        RejectedAt      DATETIME2      NULL,
        RejectionReason NVARCHAR(500)  NULL,
        PayrollRunID    INT            NULL,
        PaidAt          DATETIME2      NULL,
        RowVersion      ROWVERSION     NOT NULL,
        CONSTRAINT FK_EmployeeBonuses_PayrollRuns FOREIGN KEY (PayrollRunID) REFERENCES dbo.PayrollRuns (PayrollRunID)
    );
    CREATE INDEX IX_EmployeeBonuses_Company_Employee_Period_Status
        ON dbo.EmployeeBonuses (CompanyId, EmployeeId, PayPeriod, Status);
END;
GO

IF COL_LENGTH(N'dbo.Payslips', N'Bonus') IS NULL
    ALTER TABLE dbo.Payslips ADD Bonus DECIMAL(18,2) NULL;
GO

-- Bonuses that were created before approval was connected sit in 'Draft' and could never be
-- approved. They are left untouched: use "Submit for approval" on Payroll > Bonuses.
