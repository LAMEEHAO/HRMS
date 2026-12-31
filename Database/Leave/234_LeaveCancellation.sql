SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.LeaveApprovalBalanceSnapshots', N'U') IS NULL
    CREATE TABLE dbo.LeaveApprovalBalanceSnapshots (
        LeaveApplicationId int NOT NULL PRIMARY KEY REFERENCES dbo.LeaveApplications(Id),
        IsPaid bit NOT NULL,
        DeductionsJson nvarchar(max) NOT NULL
    );
