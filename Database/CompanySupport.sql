/* Manual compatibility migration only. Never executed by a page request.
   Back up first; separate approval is required before running against HRMS. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'ApproveHrMasterDataDeployment')),0) <> 1
    THROW 52600, 'Explicit HR master deployment approval is required.', 1;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 52601, 'Unexpected database.', 1;
IF OBJECT_ID(N'dbo.companies', N'U') IS NULL
    THROW 52602, 'Install the baseline schema first.', 1;
BEGIN TRANSACTION;
IF COL_LENGTH(N'dbo.companies',N'registration_no') IS NULL
    ALTER TABLE dbo.companies ADD registration_no nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies',N'company_type') IS NULL
    ALTER TABLE dbo.companies ADD company_type nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies',N'country') IS NULL
    ALTER TABLE dbo.companies ADD country nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies',N'state') IS NULL
    ALTER TABLE dbo.companies ADD state nvarchar(100) NULL;
IF COL_LENGTH(N'dbo.companies',N'phone') IS NULL
    ALTER TABLE dbo.companies ADD phone nvarchar(50) NULL;
IF COL_LENGTH(N'dbo.companies',N'email') IS NULL
    ALTER TABLE dbo.companies ADD email nvarchar(320) NULL;
IF COL_LENGTH(N'dbo.companies',N'website') IS NULL
    ALTER TABLE dbo.companies ADD website nvarchar(500) NULL;
COMMIT;
