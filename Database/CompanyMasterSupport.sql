/*
    HQ HRMS - Company master extension
    Safe to run repeatedly against the existing dbo.companies table.
    This does not create a replacement company table.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.companies', N'registration_no') IS NULL
BEGIN
    ALTER TABLE dbo.companies ADD registration_no nvarchar(100) NULL;
    IF COL_LENGTH(N'dbo.companies', N'company_registration_no') IS NOT NULL
        EXEC(N'UPDATE dbo.companies SET registration_no = CONVERT(nvarchar(100), company_registration_no) WHERE registration_no IS NULL;');
END;

IF COL_LENGTH(N'dbo.companies', N'company_type') IS NULL
    ALTER TABLE dbo.companies ADD company_type nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies', N'country') IS NULL
    ALTER TABLE dbo.companies ADD country nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies', N'state') IS NULL
    ALTER TABLE dbo.companies ADD state nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies', N'phone') IS NULL
    ALTER TABLE dbo.companies ADD phone nvarchar(50) NULL;
IF COL_LENGTH(N'dbo.companies', N'email') IS NULL
    ALTER TABLE dbo.companies ADD email nvarchar(320) NULL;
IF COL_LENGTH(N'dbo.companies', N'website') IS NULL
    ALTER TABLE dbo.companies ADD website nvarchar(500) NULL;

COMMIT TRANSACTION;
