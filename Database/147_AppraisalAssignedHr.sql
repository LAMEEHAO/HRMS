SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 56500,'Unexpected database.',1;
IF TRY_CONVERT(int,SESSION_CONTEXT(N'ApproveAppraisalFinalizer'))<>1 OR SESSION_CONTEXT(N'ApproveAppraisalFinalizer') IS NULL THROW 56501,'Explicit finalizer migration approval required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @lock int;
 EXEC @lock=sys.sp_getapplock @Resource=N'HRMS.AppraisalAssignedHr',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
 IF @lock<0 THROW 56502,'Migration is busy.',1;
 IF OBJECT_ID('dbo.appraisals','U') IS NULL THROW 56503,'Appraisal foundation missing.',1;
 IF COL_LENGTH('dbo.appraisals','assigned_hr_employee_id') IS NULL ALTER TABLE dbo.appraisals ADD assigned_hr_employee_id bigint NULL;
 IF NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns WHERE parent_object_id=OBJECT_ID('dbo.appraisals') AND parent_column_id=COLUMNPROPERTY(OBJECT_ID('dbo.appraisals'),'assigned_hr_employee_id','ColumnId'))
  EXEC(N'ALTER TABLE dbo.appraisals WITH CHECK ADD CONSTRAINT FK_appraisals_assigned_hr FOREIGN KEY(assigned_hr_employee_id) REFERENCES dbo.employees(id)');
 DECLARE @fk sysname=(SELECT TOP(1) f.name FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id=f.object_id WHERE k.parent_object_id=OBJECT_ID('dbo.appraisals') AND k.parent_column_id=COLUMNPROPERTY(OBJECT_ID('dbo.appraisals'),'assigned_hr_employee_id','ColumnId'));
 DECLARE @sql nvarchar(max)=N'ALTER TABLE dbo.appraisals WITH CHECK CHECK CONSTRAINT '+QUOTENAME(@fk);
 EXEC(@sql);
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
