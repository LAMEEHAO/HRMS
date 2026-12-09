-- Tabung Haji deduction: company settings + employee enrolment.
-- SQL Server. Safe to run more than once. No EF migration is included because the project
-- uploaded has no Migrations folder; if you use EF migrations, add one for the model changes
-- instead (PayrollSetup.TabungHaji* and EmployeeTabungHajiSetting) and skip this script.

IF COL_LENGTH('dbo.PayrollSetup', 'TabungHajiEnabled') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD TabungHajiEnabled bit NOT NULL
        CONSTRAINT DF_PayrollSetup_TabungHajiEnabled DEFAULT (0);

IF COL_LENGTH('dbo.PayrollSetup', 'TabungHajiMethod') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD TabungHajiMethod nvarchar(30) NOT NULL
        CONSTRAINT DF_PayrollSetup_TabungHajiMethod DEFAULT (N'FixedAmount');

IF COL_LENGTH('dbo.PayrollSetup', 'TabungHajiFixedAmount') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD TabungHajiFixedAmount decimal(18,2) NOT NULL
        CONSTRAINT DF_PayrollSetup_TabungHajiFixedAmount DEFAULT (0);

IF COL_LENGTH('dbo.PayrollSetup', 'TabungHajiPercentage') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD TabungHajiPercentage decimal(9,4) NOT NULL
        CONSTRAINT DF_PayrollSetup_TabungHajiPercentage DEFAULT (0);

IF COL_LENGTH('dbo.PayrollSetup', 'TabungHajiMinimumAmount') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD TabungHajiMinimumAmount decimal(18,2) NOT NULL
        CONSTRAINT DF_PayrollSetup_TabungHajiMinimumAmount DEFAULT (0);

IF COL_LENGTH('dbo.PayrollSetup', 'TabungHajiMaximumAmount') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD TabungHajiMaximumAmount decimal(18,2) NOT NULL
        CONSTRAINT DF_PayrollSetup_TabungHajiMaximumAmount DEFAULT (0);

IF OBJECT_ID('dbo.EmployeeTabungHajiSettings', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.EmployeeTabungHajiSettings
    (
        Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmployeeTabungHajiSettings PRIMARY KEY,
        EmployeeId    bigint        NOT NULL,
        Enabled       bit           NOT NULL CONSTRAINT DF_EmployeeTabungHajiSettings_Enabled DEFAULT (0),
        Method        nvarchar(30)  NULL,
        FixedAmount   decimal(18,2) NULL,
        Percentage    decimal(9,4)  NULL,
        EffectiveFrom date          NOT NULL,
        EffectiveTo   date          NULL,
        Remarks       nvarchar(500) NULL,
        CreatedBy     nvarchar(450) NULL,
        CreatedAt     datetime2     NOT NULL
    );

    CREATE INDEX IX_EmployeeTabungHajiSettings_EmployeeId_EffectiveFrom
        ON dbo.EmployeeTabungHajiSettings (EmployeeId, EffectiveFrom);
END

IF COL_LENGTH('dbo.EmployeeTabungHajiSettings', 'Enabled') IS NULL
    ALTER TABLE dbo.EmployeeTabungHajiSettings ADD Enabled bit NOT NULL
        CONSTRAINT DF_EmployeeTabungHajiSettings_Enabled DEFAULT (0);
