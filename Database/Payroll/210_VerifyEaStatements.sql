SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.EaStatements', N'U') IS NULL
    THROW 56301, 'dbo.EaStatements is missing. Run 209_EaStatements.sql.', 1;
IF OBJECT_ID(N'dbo.EaStatementAudits', N'U') IS NULL
    THROW 56302, 'dbo.EaStatementAudits is missing. Run 209_EaStatements.sql.', 1;
IF OBJECT_ID(N'dbo.EaEmployerSettings', N'U') IS NULL
    THROW 56303, 'dbo.EaEmployerSettings is missing. Run 209_EaStatements.sql.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_EaStatements_Employee_Year_Version' AND object_id = OBJECT_ID('dbo.EaStatements'))
    THROW 56304, 'The unique index on employee, year and version is missing.', 1;
IF OBJECT_ID(N'dbo.modules', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'PAYROLL_EA_FORM')
    PRINT 'Warning: PAYROLL_EA_FORM module was not created (no PAYROLL parent module found). Add it in Access Right Setup.';
PRINT 'EA statement schema verified.';
