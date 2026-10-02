-- =====================================================================
-- 005_LeaveModuleSchema.sql
--
-- Creates the tables backing the e-Leave module (Pages/Leave, Models/Leave).
-- These entities were added to HrmsDbContext but no table ever existed
-- for them, so the Leave pages would fail at runtime ("Invalid object
-- name") even after the compile-time issues are fixed. Run this against
-- the same database as 002_BaselineSchema.sql.
-- =====================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'[dbo].[LeaveTypes]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LeaveTypes]
    (
        [LeaveTypeID]           INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [Name]                  NVARCHAR(100)      NOT NULL,
        [Description]           NVARCHAR(500)      NULL,
        [DefaultDays]           INT                NOT NULL DEFAULT (0),
        [IsPaid]                BIT                NOT NULL DEFAULT (1),
        [CarryForwardAllowed]   BIT                NOT NULL DEFAULT (0),
        [MaxCarryForwardDays]   INT                NOT NULL DEFAULT (0),
        [IsActive]              BIT                NOT NULL DEFAULT (1)
    );

    CREATE UNIQUE INDEX [IX_LeaveTypes_Name] ON [dbo].[LeaveTypes] ([Name]);
END;
GO

IF OBJECT_ID(N'[dbo].[LeaveApplications]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LeaveApplications]
    (
        [Id]                 INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [UserId]             NVARCHAR(450)      NOT NULL,
        [EmployeeName]       NVARCHAR(200)      NOT NULL,
        [EmployeeInitials]   NVARCHAR(20)       NULL,
        [EmployeePosition]   NVARCHAR(200)      NULL,
        [ApproverUserId]     NVARCHAR(450)      NOT NULL,
        [LeaveType]          NVARCHAR(50)       NOT NULL,
        [Duration]           NVARCHAR(30)       NOT NULL,
        [FromDate]           DATETIME2          NOT NULL,
        [ToDate]             DATETIME2          NOT NULL,
        [Days]               DECIMAL(18,2)      NOT NULL DEFAULT (0),
        [Reason]             NVARCHAR(1000)     NOT NULL,
        [Status]             NVARCHAR(20)       NOT NULL DEFAULT ('Pending'),
        [AttachmentPath]     NVARCHAR(500)      NULL,
        [SubmittedAt]        DATETIME2          NOT NULL DEFAULT (SYSDATETIME()),
        [ApprovedAt]         DATETIME2          NULL,
        [ApproverComment]    NVARCHAR(1000)     NULL
    );

    CREATE INDEX [IX_LeaveApplications_UserId] ON [dbo].[LeaveApplications] ([UserId]);
    CREATE INDEX [IX_LeaveApplications_Status] ON [dbo].[LeaveApplications] ([Status]);
END;
GO

IF OBJECT_ID(N'[dbo].[LeaveBalances]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LeaveBalances]
    (
        [BalanceID]    INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [EmployeeID]   BIGINT             NULL,
        [LeaveTypeID]  INT                NULL,
        [Year]         INT                NOT NULL,
        [TotalDays]    DECIMAL(18,2)      NOT NULL DEFAULT (0),
        [UsedDays]     DECIMAL(18,2)      NULL DEFAULT (0),

        CONSTRAINT [FK_LeaveBalances_Employees] FOREIGN KEY ([EmployeeID])
            REFERENCES [dbo].[employees] ([id]) ON DELETE SET NULL,
        CONSTRAINT [FK_LeaveBalances_LeaveTypes] FOREIGN KEY ([LeaveTypeID])
            REFERENCES [dbo].[LeaveTypes] ([LeaveTypeID]) ON DELETE SET NULL
    );

    CREATE UNIQUE INDEX [IX_LeaveBalances_Employee_Type_Year]
        ON [dbo].[LeaveBalances] ([EmployeeID], [LeaveTypeID], [Year]);
END;
GO

IF OBJECT_ID(N'[dbo].[PublicHolidays]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PublicHolidays]
    (
        [Id]                  UNIQUEIDENTIFIER NOT NULL PRIMARY KEY DEFAULT (NEWID()),
        [CompanyId]           BIGINT           NOT NULL,
        [Name]                NVARCHAR(150)    NOT NULL,
        [Date]                DATETIME2        NOT NULL,
        [ApplicableState]     NVARCHAR(50)     NOT NULL DEFAULT ('ALL'),
        [IsPaid]              BIT              NOT NULL DEFAULT (1),
        [IsRecurringYearly]   BIT              NOT NULL DEFAULT (0),

        CONSTRAINT [FK_PublicHolidays_Companies] FOREIGN KEY ([CompanyId])
            REFERENCES [dbo].[companies] ([id]) ON DELETE CASCADE
    );

    CREATE INDEX [IX_PublicHolidays_CompanyId_Date] ON [dbo].[PublicHolidays] ([CompanyId], [Date]);
END;
GO

IF OBJECT_ID(N'[dbo].[LeavePolicyRules]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LeavePolicyRules]
    (
        [Id]                          UNIQUEIDENTIFIER NOT NULL PRIMARY KEY DEFAULT (NEWID()),
        [CompanyId]                   BIGINT           NOT NULL,
        [LeaveTypeName]               NVARCHAR(100)    NOT NULL,
        [AnnualEntitlementDays]       DECIMAL(5,1)     NOT NULL DEFAULT (0),
        [MaxCarryForwardDays]         DECIMAL(5,1)     NOT NULL DEFAULT (0),
        [CarryForwardExpiryMonths]    INT              NOT NULL DEFAULT (3),
        [AllowHalfDay]                BIT              NOT NULL DEFAULT (1),
        [AllowUnpaidIfExhausted]      BIT              NOT NULL DEFAULT (0),
        [RequiresMedicalCertificate]  BIT              NOT NULL DEFAULT (0),
        [McRequiredAfterDays]         INT              NOT NULL DEFAULT (1),
        [AllowedDuringProbation]      BIT              NOT NULL DEFAULT (0),

        CONSTRAINT [FK_LeavePolicyRules_Companies] FOREIGN KEY ([CompanyId])
            REFERENCES [dbo].[companies] ([id]) ON DELETE CASCADE
    );

    CREATE UNIQUE INDEX [IX_LeavePolicyRules_Company_Type]
        ON [dbo].[LeavePolicyRules] ([CompanyId], [LeaveTypeName]);
END;
GO
