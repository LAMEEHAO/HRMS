IF OBJECT_ID(N'dbo.FiscalYearSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.FiscalYearSettings (
        Id int IDENTITY PRIMARY KEY,
        CompanyId bigint NOT NULL UNIQUE REFERENCES dbo.companies(id),
        StartMonth int NOT NULL,
        StartDay int NOT NULL,
        LabelBy nvarchar(max) NOT NULL,
        LeaveCycle nvarchar(max) NOT NULL,
        UpdatedAt datetime2 NULL,
        UpdatedBy nvarchar(max) NULL
    );
END;

IF COL_LENGTH(N'dbo.LeaveTypes', N'CompanyId') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.LeaveTypes)
        THROW 51000, 'Existing leave types need explicit company assignment.', 1;
    ALTER TABLE dbo.LeaveTypes ADD CompanyId bigint NOT NULL
        CONSTRAINT FK_PersonalLeaveTypes_Companies REFERENCES dbo.companies(id);
END;
