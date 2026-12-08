SET XACT_ABORT ON;

IF OBJECT_ID('dbo.PayrollErrorReports', 'U') IS NULL
    CREATE TABLE dbo.PayrollErrorReports (
        Id             INT             IDENTITY PRIMARY KEY,
        PayrollRunId   INT             NOT NULL,
        PayrollItemId  INT             NOT NULL,
        EmployeeId     INT             NOT NULL,
        Sections       NVARCHAR (200)  DEFAULT ('') NOT NULL,
        Description    NVARCHAR (2000) NOT NULL,
        ReportedAt     DATETIME2       NOT NULL,
        Status         NVARCHAR (30)   DEFAULT ('Pending') NOT NULL,
        ResolutionType NVARCHAR (20)   NULL,
        AdminRemarks   NVARCHAR (2000) NULL,
        ResolvedAt     DATETIME2       NULL,
        ResolvedBy     NVARCHAR (450)  NULL
    );
ELSE
    BEGIN
        IF COL_LENGTH('dbo.PayrollErrorReports', 'Sections') IS NULL
            ALTER TABLE dbo.PayrollErrorReports
                ADD Sections NVARCHAR (200) DEFAULT ('') NOT NULL;
        IF COL_LENGTH('dbo.PayrollErrorReports', 'ResolutionType') IS NULL
            ALTER TABLE dbo.PayrollErrorReports
                ADD ResolutionType NVARCHAR (20) NULL;
        IF COL_LENGTH('dbo.PayrollErrorReports', 'ResolvedBy') IS NULL
            ALTER TABLE dbo.PayrollErrorReports
                ADD ResolvedBy NVARCHAR (450) NULL;
    END

IF COL_LENGTH('dbo.PayrollItems', 'EmployeeViewedAt') IS NULL
    ALTER TABLE dbo.PayrollItems
        ADD EmployeeViewedAt DATETIME2 NULL;

IF OBJECT_ID('dbo.PayrollCarryOverItems', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.PayrollCarryOverItems (
        Id             INT             IDENTITY PRIMARY KEY,
        EmployeeId     BIGINT          NOT NULL,
        SourceRunId    INT             NULL,
        SourceReportId INT             NULL,
        ClaimId        INT             NULL,
        TargetRunId    INT             NULL,
        Section        NVARCHAR (30)   NOT NULL,
        Description    NVARCHAR (500)  NOT NULL,
        Amount         DECIMAL (18, 2) NOT NULL, -- positive = owed to employee, negative = deduct
        Status         NVARCHAR (20)   DEFAULT ('Pending') NOT NULL,
        CreatedAt      DATETIME2       NOT NULL,
        CreatedBy      NVARCHAR (450)  NULL,
        AppliedAt      DATETIME2       NULL
    );

    CREATE UNIQUE INDEX UX_PayrollCarryOverItems_ClaimId
        ON dbo.PayrollCarryOverItems (ClaimId)
        WHERE ClaimId IS NOT NULL;
END;

IF OBJECT_ID('dbo.ClaimApplications', 'U') IS NULL
    CREATE TABLE dbo.ClaimApplications (
        Id              INT             IDENTITY PRIMARY KEY,
        EmployeeId      BIGINT          NOT NULL,
        UserId          BIGINT          NOT NULL,
        ClaimType       NVARCHAR (50)   NOT NULL,
        ClaimDate       DATETIME2       NOT NULL,
        Amount          DECIMAL (18, 2) NOT NULL,
        Description     NVARCHAR (1000) NOT NULL,
        ReceiptPath     NVARCHAR (500)  NULL,
        Status          NVARCHAR (20)   DEFAULT ('Pending') NOT NULL,
        SubmittedAt     DATETIME2       NOT NULL,
        DecidedAt       DATETIME2       NULL,
        DecidedBy       BIGINT          NULL,
        ApproverComment NVARCHAR (1000) NULL
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.ClaimApplications')
                 AND name = N'IX_ClaimApplications_Employee_Status_Id')
    CREATE INDEX IX_ClaimApplications_Employee_Status_Id
        ON dbo.ClaimApplications (EmployeeId, Status, Id DESC);

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.PayrollErrorReports')
                 AND name = N'IX_PayrollErrorReports_Run_Employee_Status')
    CREATE INDEX IX_PayrollErrorReports_Run_Employee_Status
        ON dbo.PayrollErrorReports (PayrollRunId, EmployeeId, Status);

IF OBJECT_ID('dbo.CompanyShifts', 'U') IS NULL
    CREATE TABLE dbo.CompanyShifts (
        Id           BIGINT        IDENTITY PRIMARY KEY,
        CompanyId    BIGINT        NOT NULL,
        DayOfWeek    INT           NOT NULL,
        Name         NVARCHAR (60) NOT NULL,
        StartTime    TIME (0)      NOT NULL,
        EndTime      TIME (0)      NOT NULL,
        BreakMinutes INT           DEFAULT (0) NOT NULL,
        SortOrder    INT           DEFAULT (0) NOT NULL,
        CONSTRAINT FK_CompanyShifts_Company FOREIGN KEY (CompanyId) REFERENCES dbo.companies (id)
    );