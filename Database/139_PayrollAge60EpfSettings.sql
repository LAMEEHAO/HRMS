/* Optional compatibility upgrade for databases missing the incoming payroll settings.
   No recalculation or payroll processing. Existing settings are never overwritten.
   Explicit approval in the same connection:
   EXEC sys.sp_set_session_context @key=N'ApprovePayrollAge60EpfSettings',@value=1; */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApprovePayrollAge60EpfSettings')),0)<>1
 THROW 56240,'Explicit payroll EPF schema upgrade approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
 THROW 56241,'Unexpected database; verify target.',1;
IF OBJECT_ID('dbo.PayrollSetup','U') IS NULL THROW 56242,'PayrollSetup is required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 IF COL_LENGTH('dbo.PayrollSetup','EpfEmployeeRateAge60Plus') IS NULL
  ALTER TABLE dbo.PayrollSetup ADD EpfEmployeeRateAge60Plus decimal(18,6) NOT NULL CONSTRAINT DF_PayrollSetup_EpfEmployeeRateAge60Plus DEFAULT(0);
 IF COL_LENGTH('dbo.PayrollSetup','EpfEmployerRateAge60Plus') IS NULL
  ALTER TABLE dbo.PayrollSetup ADD EpfEmployerRateAge60Plus decimal(18,6) NOT NULL CONSTRAINT DF_PayrollSetup_EpfEmployerRateAge60Plus DEFAULT(0.04);
 COMMIT;
 PRINT 'EPF age-60 settings columns ready; existing configured rates and payroll records unchanged.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK; THROW;
END CATCH;
