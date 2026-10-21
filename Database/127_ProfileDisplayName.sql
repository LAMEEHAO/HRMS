/* User-approved additive change. No backfill or account/employee/payroll identity changes.
   EXEC sys.sp_set_session_context @key=N'ApproveProfileDisplayName',@value=1; */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveProfileDisplayName')),0)<>1 THROW 55820,'Explicit Profile Display Name approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 55821,'Unexpected database. Verify the target.',1;
IF OBJECT_ID('dbo.users','U') IS NULL THROW 55822,'Existing user table is required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 IF COL_LENGTH('dbo.users','display_name') IS NULL
  ALTER TABLE dbo.users ADD display_name nvarchar(60) NULL;
 IF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.users') AND name='display_name' AND TYPE_NAME(user_type_id)='nvarchar' AND max_length=120 AND is_nullable=1)
  THROW 55823,'Existing display_name schema differs; review it instead of overwriting.',1;
 COMMIT TRANSACTION;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;
