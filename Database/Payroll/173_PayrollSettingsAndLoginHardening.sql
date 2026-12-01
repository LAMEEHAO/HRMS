/* Run in the same connection after setting:
   EXEC sys.sp_set_session_context @key=N'ApprovePayrollSettingsAndLoginHardening', @value=1; */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'ApprovePayrollSettingsAndLoginHardening')), 0) <> 1
    THROW 56920, 'Explicit payroll and login hardening approval is required.', 1;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56921, 'Unexpected database; verify target.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    IF COL_LENGTH(N'dbo.users', N'login_failure_locked_until') IS NULL
        ALTER TABLE dbo.users ADD login_failure_locked_until datetimeoffset(7) NULL;

    IF COL_LENGTH(N'dbo.PayrollSetup', N'SettingsCompanyId') IS NULL
        ALTER TABLE dbo.PayrollSetup ADD SettingsCompanyId bigint NULL;

    EXEC sys.sp_executesql N'
        IF (SELECT COUNT(*) FROM dbo.PayrollSetup WHERE SettingsCompanyId IS NULL) > 1
            THROW 56922, ''Multiple legacy payroll setup rows exist. Reconcile them before upgrading.'', 1;
        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N''dbo.PayrollSetup'')
                       AND name = N''IX_PayrollSetup_SettingsCompanyId'')
            CREATE UNIQUE INDEX IX_PayrollSetup_SettingsCompanyId ON dbo.PayrollSetup(SettingsCompanyId);
        IF OBJECT_ID(N''dbo.FK_PayrollSetup_companies_SettingsCompanyId'', N''F'') IS NULL
            ALTER TABLE dbo.PayrollSetup WITH CHECK ADD CONSTRAINT FK_PayrollSetup_companies_SettingsCompanyId
                FOREIGN KEY (SettingsCompanyId) REFERENCES dbo.companies(id);
    ';

    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
