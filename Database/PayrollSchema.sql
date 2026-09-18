/*
  Additive, idempotent schema extension for the e-Leave & Payroll module.
  It preserves all existing HQHRMS tables and data and only creates missing
  module tables, columns, indexes, and the PayrollItems relationship.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.LeaveApplications', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.LeaveApplications
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_LeaveApplications PRIMARY KEY,
        UserId nvarchar(450) NOT NULL,
        EmployeeName nvarchar(200) NOT NULL,
        EmployeeInitials nvarchar(20) NOT NULL,
        EmployeePosition nvarchar(200) NOT NULL,
        ApproverUserId nvarchar(450) NOT NULL,
        LeaveType nvarchar(50) NOT NULL,
        Duration nvarchar(30) NOT NULL,
        FromDate datetime2 NOT NULL,
        ToDate datetime2 NOT NULL,
        Days decimal(18,2) NOT NULL,
        Reason nvarchar(1000) NOT NULL,
        Status nvarchar(20) NOT NULL CONSTRAINT DF_LeaveApplications_Status DEFAULT N'Pending',
        AttachmentPath nvarchar(500) NULL,
        SubmittedAt datetime2 NOT NULL CONSTRAINT DF_LeaveApplications_SubmittedAt DEFAULT SYSUTCDATETIME(),
        ApprovedAt datetime2 NULL,
        ApproverComment nvarchar(1000) NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_LeaveApplications_UserId' AND object_id = OBJECT_ID(N'dbo.LeaveApplications'))
    CREATE INDEX IX_LeaveApplications_UserId ON dbo.LeaveApplications(UserId);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_LeaveApplications_ApproverUserId' AND object_id = OBJECT_ID(N'dbo.LeaveApplications'))
    CREATE INDEX IX_LeaveApplications_ApproverUserId ON dbo.LeaveApplications(ApproverUserId);

IF OBJECT_ID(N'dbo.Notifications', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Notifications
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY,
        UserId nvarchar(450) NOT NULL,
        Title nvarchar(200) NOT NULL,
        Message nvarchar(1000) NOT NULL,
        CreatedAt datetime2 NOT NULL,
        IsRead bit NOT NULL CONSTRAINT DF_Notifications_IsRead DEFAULT 0
    );
END;

IF OBJECT_ID(N'dbo.PayrollRuns', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.PayrollRuns', N'EmployeeCount') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD EmployeeCount int NOT NULL CONSTRAINT DF_PayrollRuns_EmployeeCount DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalGross') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalGross decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalGross DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalEmployeeDeductions') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalEmployeeDeductions decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalEmployeeDeductions DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalNetPayout') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalNetPayout decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalNetPayout DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalEmployerContributions') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalEmployerContributions decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalEmployerContributions DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalEpfEmployee') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalEpfEmployee decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalEpfEmployee DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalEpfEmployer') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalEpfEmployer decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalEpfEmployer DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalSocsoEmployee') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalSocsoEmployee decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalSocsoEmployee DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalSocsoEmployer') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalSocsoEmployer decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalSocsoEmployer DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalEisEmployee') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalEisEmployee decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalEisEmployee DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalEisEmployer') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalEisEmployer decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalEisEmployer DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'TotalPcb') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD TotalPcb decimal(18,2) NOT NULL CONSTRAINT DF_PayrollRuns_TotalPcb DEFAULT 0;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'CreatedBy') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD CreatedBy nvarchar(450) NULL;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'CreatedAt') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD CreatedAt datetime2 NULL;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'ApprovedBy') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD ApprovedBy nvarchar(450) NULL;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'ApprovedAt') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD ApprovedAt datetime2 NULL;
    IF COL_LENGTH(N'dbo.PayrollRuns', N'RejectionReason') IS NULL
        ALTER TABLE dbo.PayrollRuns ADD RejectionReason nvarchar(1000) NULL;
END;

IF OBJECT_ID(N'dbo.PayrollItems', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PayrollItems
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PayrollItems PRIMARY KEY,
        PayrollRunId int NOT NULL,
        EmployeeId int NOT NULL,
        EmployeeName nvarchar(200) NOT NULL,
        EmployeeNumber nvarchar(50) NOT NULL,
        Department nvarchar(100) NOT NULL,
        BasicSalary decimal(18,2) NOT NULL,
        Allowance decimal(18,2) NOT NULL,
        Overtime decimal(18,2) NOT NULL,
        Bonus decimal(18,2) NOT NULL,
        GrossSalary decimal(18,2) NOT NULL,
        EpfEmployee decimal(18,2) NOT NULL,
        SocsoEmployee decimal(18,2) NOT NULL,
        EisEmployee decimal(18,2) NOT NULL,
        Pcb decimal(18,2) NOT NULL,
        OtherDeductions decimal(18,2) NOT NULL,
        TotalDeductions decimal(18,2) NOT NULL,
        NetSalary decimal(18,2) NOT NULL,
        EpfEmployer decimal(18,2) NOT NULL,
        SocsoEmployer decimal(18,2) NOT NULL,
        EisEmployer decimal(18,2) NOT NULL,
        TotalEmployerContribution decimal(18,2) NOT NULL,
        CONSTRAINT FK_PayrollItems_PayrollRuns_PayrollRunId
            FOREIGN KEY (PayrollRunId) REFERENCES dbo.PayrollRuns(PayrollRunID) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PayrollItems_PayrollRunId' AND object_id = OBJECT_ID(N'dbo.PayrollItems'))
    CREATE INDEX IX_PayrollItems_PayrollRunId ON dbo.PayrollItems(PayrollRunId);

IF OBJECT_ID(N'dbo.PayrollSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PayrollSettings
    (
        Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PayrollSettings PRIMARY KEY,
        PayrollFrequency nvarchar(30) NOT NULL CONSTRAINT DF_PayrollSettings_Frequency DEFAULT N'Monthly',
        PayDay int NOT NULL CONSTRAINT DF_PayrollSettings_PayDay DEFAULT 28,
        PayrollCutoffDay int NOT NULL CONSTRAINT DF_PayrollSettings_Cutoff DEFAULT 20,
        Currency nvarchar(10) NOT NULL CONSTRAINT DF_PayrollSettings_Currency DEFAULT N'MYR',
        EpfEnabled bit NOT NULL CONSTRAINT DF_PayrollSettings_Epf DEFAULT 1,
        SocsoEnabled bit NOT NULL CONSTRAINT DF_PayrollSettings_Socso DEFAULT 1,
        EisEnabled bit NOT NULL CONSTRAINT DF_PayrollSettings_Eis DEFAULT 1,
        PcbEnabled bit NOT NULL CONSTRAINT DF_PayrollSettings_Pcb DEFAULT 1,
        BankName nvarchar(200) NOT NULL CONSTRAINT DF_PayrollSettings_BankName DEFAULT N'',
        BankAccountName nvarchar(200) NOT NULL CONSTRAINT DF_PayrollSettings_AccountName DEFAULT N'',
        BankAccountNumber nvarchar(100) NOT NULL CONSTRAINT DF_PayrollSettings_AccountNumber DEFAULT N'',
        BankFileFormat nvarchar(100) NOT NULL CONSTRAINT DF_PayrollSettings_FileFormat DEFAULT N'',
        CompanyName nvarchar(200) NOT NULL CONSTRAINT DF_PayrollSettings_CompanyName DEFAULT N'',
        CompanyRegistrationNumber nvarchar(100) NOT NULL CONSTRAINT DF_PayrollSettings_Registration DEFAULT N'',
        UpdatedAt datetime2 NOT NULL CONSTRAINT DF_PayrollSettings_UpdatedAt DEFAULT SYSUTCDATETIME(),
        UpdatedBy nvarchar(450) NULL
    );
END;

COMMIT TRANSACTION;
