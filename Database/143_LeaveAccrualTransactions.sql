IF OBJECT_ID('dbo.LeaveAccrualTransactions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.LeaveAccrualTransactions
    (
        AccrualTransactionID BIGINT IDENTITY(1,1) NOT NULL
            CONSTRAINT PK_LeaveAccrualTransactions PRIMARY KEY,

        BalanceID INT NOT NULL,
        EmployeeID BIGINT NOT NULL,
        LeaveTypeID INT NOT NULL,
        LeaveYear INT NOT NULL,

        AccrualDate DATE NOT NULL,
        AccrualPeriodKey NVARCHAR(50) NOT NULL,
        AccrualMethod NVARCHAR(30) NOT NULL,

        AccruedDays DECIMAL(18,2) NOT NULL,

        CreatedAt DATETIME2(0) NOT NULL
            CONSTRAINT DF_LeaveAccrualTransactions_CreatedAt
            DEFAULT (SYSDATETIME()),

        CONSTRAINT FK_LeaveAccrualTransactions_LeaveBalances
            FOREIGN KEY (BalanceID)
            REFERENCES dbo.LeaveBalances(BalanceID),

        CONSTRAINT CK_LeaveAccrualTransactions_AccruedDays
            CHECK (AccruedDays > 0)
    );

END;
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE name = 'UX_LeaveAccrualTransactions_OncePerEmployment'
      AND object_id = OBJECT_ID('dbo.LeaveAccrualTransactions')
)
BEGIN
    CREATE UNIQUE INDEX UX_LeaveAccrualTransactions_OncePerEmployment
        ON dbo.LeaveAccrualTransactions
        (
            EmployeeID,
            LeaveTypeID
        )
        WHERE AccrualPeriodKey = 'ONCE';
END;
GO
