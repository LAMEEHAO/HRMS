SET NOCOUNT ON;
IF COL_LENGTH('dbo.LeaveTypes','ProRateFirstYear') IS NULL OR COL_LENGTH('dbo.LeaveTypes','RequiresAttachment') IS NULL
 THROW 56982,'Merged leave fields are missing.',1;
IF OBJECT_ID('dbo.LeaveEntitlementCalculationRules','V') IS NULL
 THROW 56983,'Leave calculation rule normalization is missing.',1;
IF OBJECT_ID('dbo.AccItems','U') IS NULL OR OBJECT_ID('dbo.AccStockDocuments','U') IS NULL OR OBJECT_ID('dbo.AccSerials','U') IS NULL
 THROW 56984,'Accounting V2 tables are missing.',1;
IF NOT EXISTS(SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='ACCOUNTING_V2')
 THROW 56985,'Accounting V2 module setup is missing.',1;
-- Force SQL Server to bind every calculation dependency without changing balances.
SELECT TOP(0) * FROM dbo.LeaveEntitlementCalculationRules;
PRINT 'Merged leave and accounting setup verified.';
