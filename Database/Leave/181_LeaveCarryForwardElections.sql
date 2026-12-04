SET XACT_ABORT ON;
SET NOCOUNT ON;

-- Install against an existing e-Leave schema. Existing setups start with elections disabled.
IF OBJECT_ID(N'dbo.FiscalYearSettings', N'U') IS NULL OR OBJECT_ID(N'dbo.LeaveBalances', N'U') IS NULL
    THROW 57201, 'The fiscal year and leave balance tables are required.', 1;

IF COL_LENGTH(N'dbo.FiscalYearSettings', N'CarryElectionEnabled') IS NULL
    ALTER TABLE dbo.FiscalYearSettings ADD CarryElectionEnabled bit NOT NULL
        CONSTRAINT DF_FiscalYearSettings_CarryElectionEnabled DEFAULT (0);

IF COL_LENGTH(N'dbo.FiscalYearSettings', N'CarryElectionOpenDays') IS NULL
    ALTER TABLE dbo.FiscalYearSettings ADD CarryElectionOpenDays int NOT NULL
        CONSTRAINT DF_FiscalYearSettings_CarryElectionOpenDays DEFAULT (60);

IF COL_LENGTH(N'dbo.FiscalYearSettings', N'CarryDefaultChoice') IS NULL
    ALTER TABLE dbo.FiscalYearSettings ADD CarryDefaultChoice nvarchar(10) NOT NULL
        CONSTRAINT DF_FiscalYearSettings_CarryDefaultChoice DEFAULT (N'Carry');

IF OBJECT_ID(N'dbo.LeaveCarryForwardElections', N'U') IS NULL
    CREATE TABLE dbo.LeaveCarryForwardElections
    (
        Id int IDENTITY PRIMARY KEY,
        CompanyId bigint NOT NULL,
        EmployeeId bigint NOT NULL,
        LeaveTypeId int NOT NULL,
        FromYear int NOT NULL,
        Choice nvarchar(10) NOT NULL,
        UnusedDays decimal(18,2) NOT NULL,
        CapDays int NOT NULL,
        ElectedAt datetime2(7) NOT NULL,
        ElectedBy bigint NULL,
        CONSTRAINT CK_LeaveCarryForwardElections_Choice CHECK (Choice IN (N'Carry', N'Forfeit')),
        CONSTRAINT UQ_LeaveCarryForwardElections_EmployeeTypeYear UNIQUE (EmployeeId, LeaveTypeId, FromYear)
    );
GO

CREATE OR ALTER FUNCTION dbo.fn_CarryForwardCalc (@PrevLabel int, @CompanyId bigint)
RETURNS TABLE
AS
RETURN
(
    SELECT balance.EmployeeID, balance.LeaveTypeID, remaining.Days AS Rem,
           CAST(result.Days AS decimal(18,2)) AS Carry,
           CAST(remaining.Days - result.Days AS decimal(18,2)) AS Forfeit
    FROM dbo.LeaveBalances AS balance
    JOIN dbo.Employees AS employee ON employee.id = balance.EmployeeID AND employee.company_id = @CompanyId
    JOIN dbo.LeaveTypes AS leaveType ON leaveType.LeaveTypeID = balance.LeaveTypeID
        AND (leaveType.CompanyId = @CompanyId OR leaveType.CompanyId IS NULL)
    LEFT JOIN dbo.FiscalYearSettings AS settings ON settings.CompanyId = @CompanyId
    LEFT JOIN dbo.LeaveCarryForwardElections AS election
        ON election.CompanyId = @CompanyId
        AND election.EmployeeId = balance.EmployeeID
        AND election.LeaveTypeId = balance.LeaveTypeID
        AND election.FromYear = balance.Year
    CROSS APPLY (VALUES (COALESCE(balance.TotalDays, 0) - COALESCE(balance.UsedDays, 0))) AS unused(Days)
    CROSS APPLY (VALUES (CASE WHEN unused.Days > 0 THEN unused.Days ELSE 0 END)) AS remaining(Days)
    CROSS APPLY (VALUES (
        CASE WHEN leaveType.CarryForwardAllowed = 0 THEN 0
             WHEN settings.CarryElectionEnabled = 1
                  AND COALESCE(election.Choice, settings.CarryDefaultChoice, N'Carry') = N'Forfeit' THEN 0
             WHEN remaining.Days > leaveType.MaxCarryForwardDays THEN leaveType.MaxCarryForwardDays
             ELSE remaining.Days END
    )) AS result(Days)
    WHERE balance.Year = @PrevLabel
);
