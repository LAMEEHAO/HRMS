-- =====================================================================
-- 006_PayrollModuleSchema.sql
--
-- Creates the tables used by the payroll Razor Pages and EF models.
-- This script is repeatable and safe to run against an existing database.
-- =====================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[dbo].[PayrollRuns]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PayrollRuns]
    (
        [PayrollRunID]                 INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [PayPeriod]                    NVARCHAR(50) NOT NULL,
        [PayDate]                      DATETIME2 NULL,
        [Status]                       NVARCHAR(50) NULL,
        [EmployeeCount]                INT NOT NULL DEFAULT (0),
        [TotalGross]                   DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEmployeeDeductions]      DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalNetPayout]               DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEmployerContributions]   DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEpfEmployee]             DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEpfEmployer]             DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalSocsoEmployee]           DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalSocsoEmployer]           DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEisEmployee]             DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEisEmployer]             DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalPcb]                     DECIMAL(18,2) NOT NULL DEFAULT (0),
        [CreatedBy]                    NVARCHAR(450) NULL,
        [CreatedAt]                    DATETIME2 NULL,
        [ApprovedBy]                   NVARCHAR(450) NULL,
        [ApprovedAt]                   DATETIME2 NULL,
        [RejectionReason]              NVARCHAR(1000) NULL
    );
END;
GO

IF OBJECT_ID(N'[dbo].[PayrollItems]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PayrollItems]
    (
        [Id]                       INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [PayrollRunId]             INT NOT NULL,
        [EmployeeId]               INT NOT NULL,
        [EmployeeName]             NVARCHAR(200) NOT NULL,
        [EmployeeNumber]           NVARCHAR(50) NOT NULL,
        [Department]               NVARCHAR(100) NOT NULL,
        [BasicSalary]              DECIMAL(18,2) NOT NULL DEFAULT (0),
        [Allowance]                DECIMAL(18,2) NOT NULL DEFAULT (0),
        [Overtime]                 DECIMAL(18,2) NOT NULL DEFAULT (0),
        [Bonus]                    DECIMAL(18,2) NOT NULL DEFAULT (0),
        [GrossSalary]              DECIMAL(18,2) NOT NULL DEFAULT (0),
        [EpfEmployee]              DECIMAL(18,2) NOT NULL DEFAULT (0),
        [SocsoEmployee]            DECIMAL(18,2) NOT NULL DEFAULT (0),
        [EisEmployee]              DECIMAL(18,2) NOT NULL DEFAULT (0),
        [Pcb]                      DECIMAL(18,2) NOT NULL DEFAULT (0),
        [OtherDeductions]          DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalDeductions]          DECIMAL(18,2) NOT NULL DEFAULT (0),
        [NetSalary]                DECIMAL(18,2) NOT NULL DEFAULT (0),
        [EpfEmployer]              DECIMAL(18,2) NOT NULL DEFAULT (0),
        [SocsoEmployer]            DECIMAL(18,2) NOT NULL DEFAULT (0),
        [EisEmployer]              DECIMAL(18,2) NOT NULL DEFAULT (0),
        [TotalEmployerContribution] DECIMAL(18,2) NOT NULL DEFAULT (0),
        CONSTRAINT [FK_PayrollItems_PayrollRuns]
            FOREIGN KEY ([PayrollRunId]) REFERENCES [dbo].[PayrollRuns] ([PayrollRunID])
    );

    CREATE INDEX [IX_PayrollItems_PayrollRunId]
        ON [dbo].[PayrollItems] ([PayrollRunId]);
END;
GO

IF OBJECT_ID(N'[dbo].[Payslips]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Payslips]
    (
        [PayslipID]       INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [PayrollRunID]    INT NULL,
        [EmployeeID]      INT NULL,
        [BasicSalary]     DECIMAL(18,2) NOT NULL DEFAULT (0),
        [Allowances]      DECIMAL(18,2) NULL,
        [Overtime]        DECIMAL(18,2) NULL,
        [GrossPay]        DECIMAL(18,2) NOT NULL DEFAULT (0),
        [EPF_Deduction]   DECIMAL(18,2) NULL,
        [SOCSO_Deduction] DECIMAL(18,2) NULL,
        [PCB_Deduction]   DECIMAL(18,2) NULL,
        [TotalDeductions] DECIMAL(18,2) NOT NULL DEFAULT (0),
        [NetPay]          DECIMAL(18,2) NOT NULL DEFAULT (0),
        CONSTRAINT [FK_Payslips_PayrollRuns]
            FOREIGN KEY ([PayrollRunID]) REFERENCES [dbo].[PayrollRuns] ([PayrollRunID])
    );

    CREATE INDEX [IX_Payslips_EmployeeID]
        ON [dbo].[Payslips] ([EmployeeID]);
END;
GO

IF OBJECT_ID(N'[dbo].[PayrollSetup]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PayrollSetup]
    (
        [Id]                              INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [CompanyId]                       UNIQUEIDENTIFIER NULL,
        [IncompleteMonthBasis]            NVARCHAR(50) NOT NULL DEFAULT ('CalendarDays'),
        [IncompleteMonthFixedDays]        INT NULL DEFAULT (26),
        [NormalHoursPerDay]               INT NULL DEFAULT (8),
        [OrdinaryRateBasis]               NVARCHAR(50) NOT NULL DEFAULT ('Fixed'),
        [OrdinaryRateFixedDays]           INT NULL DEFAULT (26),
        [OtEpfApplicable]                 BIT NULL DEFAULT (1),
        [OtEligibleWage]                  DECIMAL(18,2) NULL DEFAULT (4000),
        [OtPcbApplicable]                 BIT NULL DEFAULT (1),
        [OtRateNormalDay]                 DECIMAL(5,2) NULL DEFAULT (1.5),
        [OtRatePublicHoliday]             DECIMAL(5,2) NULL DEFAULT (3),
        [OtRateRestDay]                   DECIMAL(5,2) NULL DEFAULT (2),
        [PublicHolidayWorkedDays]         DECIMAL(5,2) NULL DEFAULT (2),
        [RestDayFullDayFactor]            DECIMAL(5,2) NULL DEFAULT (1),
        [RestDayHalfDayFactor]            DECIMAL(5,2) NULL DEFAULT (0.5),
        [UnpaidLeaveBasis]                NVARCHAR(50) NOT NULL DEFAULT ('CalendarDays'),
        [UnpaidLeaveFixedDays]            INT NULL DEFAULT (26),
        [LastUpdatedAt]                   DATETIME2 NOT NULL DEFAULT (SYSUTCDATETIME()),
        [LastUpdatedBy]                   NVARCHAR(450) NULL,
        [WorkingDaysPerMonth]             DECIMAL(18,2) NOT NULL DEFAULT (26),
        [WorkingHoursPerDay]              DECIMAL(18,2) NOT NULL DEFAULT (8),
        [EpfEmployeeMultiplier]           DECIMAL(18,6) NOT NULL DEFAULT (0.11),
        [EpfEmployerMultiplier]           DECIMAL(18,6) NOT NULL DEFAULT (0.13),
        [SocsoEmployeeMultiplier]         DECIMAL(18,6) NOT NULL DEFAULT (0.005),
        [SocsoEmployerMultiplier]         DECIMAL(18,6) NOT NULL DEFAULT (0.0175),
        [EisEmployeeMultiplier]           DECIMAL(18,6) NOT NULL DEFAULT (0.002),
        [EisEmployerMultiplier]           DECIMAL(18,6) NOT NULL DEFAULT (0.002),
        [PcbMultiplier]                   DECIMAL(18,6) NOT NULL DEFAULT (1),
        [EpfEmployeeRate]                 DECIMAL(18,6) NOT NULL DEFAULT (0.11),
        [EpfEmployerRateBelowThreshold]   DECIMAL(18,6) NOT NULL DEFAULT (0.13),
        [EpfEmployerRateAboveThreshold]   DECIMAL(18,6) NOT NULL DEFAULT (0.12),
        [EpfEmployerRateThreshold]        DECIMAL(18,2) NOT NULL DEFAULT (5000),
        [EpfPercentageCalculationThreshold] DECIMAL(18,2) NOT NULL DEFAULT (20000),
        [SocsoEmployeeRate]               DECIMAL(18,6) NOT NULL DEFAULT (0.005),
        [SocsoEmployerRate]               DECIMAL(18,6) NOT NULL DEFAULT (0.0175),
        [SocsoWageCeiling]                DECIMAL(18,2) NOT NULL DEFAULT (6000),
        [EisEmployeeRate]                 DECIMAL(18,6) NOT NULL DEFAULT (0.002),
        [EisEmployerRate]                 DECIMAL(18,6) NOT NULL DEFAULT (0.002),
        [EisWageCeiling]                  DECIMAL(18,2) NOT NULL DEFAULT (6000),
        [PcbIndividualRelief]             DECIMAL(18,2) NOT NULL DEFAULT (9000),
        [PcbEpfReliefLimit]               DECIMAL(18,2) NOT NULL DEFAULT (4000),
        [PcbMinimumAmount]                DECIMAL(18,2) NOT NULL DEFAULT (10),
        [PcbRoundingUnit]                 DECIMAL(18,2) NOT NULL DEFAULT (0.05),
        [PcbSpecificationVersion]         NVARCHAR(20) NOT NULL DEFAULT ('2026')
    );
END;
GO
