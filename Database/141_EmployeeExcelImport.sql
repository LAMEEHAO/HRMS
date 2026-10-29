/* Approved employee-import staging only. No employees, salaries, logins or grants are seeded.
   EXEC sys.sp_set_session_context @key=N'ApproveEmployeeExcelImport',@value=1; */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveEmployeeExcelImport')),0)<>1
 THROW 56250,'Employee import schema approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
 THROW 56251,'Unexpected employee-import database target.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 IF OBJECT_ID('dbo.employee_import_batches','U') IS NULL
 BEGIN
  CREATE TABLE dbo.employee_import_batches (
   id uniqueidentifier NOT NULL CONSTRAINT PK_employee_import_batches PRIMARY KEY,
   company_id bigint NOT NULL,
   requested_by bigint NOT NULL,
   created_at datetimeoffset NOT NULL,
   expires_at datetimeoffset NOT NULL,
   completed_at datetimeoffset NULL,
   status nvarchar(16) NOT NULL,
   row_count int NOT NULL,
   protected_payload varbinary(max) NULL,
   results_json nvarchar(max) NULL,
   row_version rowversion NOT NULL,
   CONSTRAINT FK_employee_import_batches_company FOREIGN KEY(company_id) REFERENCES dbo.companies(id),
   CONSTRAINT FK_employee_import_batches_requester FOREIGN KEY(requested_by) REFERENCES dbo.users(id),
   CONSTRAINT CK_employee_import_batches_status CHECK(status IN(N'Preview',N'Completed',N'Cancelled',N'Expired')),
   CONSTRAINT CK_employee_import_batches_count CHECK(row_count BETWEEN 1 AND 100),
   CONSTRAINT CK_employee_import_batches_expiry CHECK(expires_at>created_at)
  );
 END;
 IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employee_import_batches') AND name='IX_employee_import_batches_owner')
  CREATE INDEX IX_employee_import_batches_owner ON dbo.employee_import_batches(company_id,requested_by,created_at);
 IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employee_import_batches') AND name='IX_employee_import_batches_expiry')
  CREATE INDEX IX_employee_import_batches_expiry ON dbo.employee_import_batches(expires_at);
 COMMIT;
 PRINT 'Employee import staging ready; existing HRMS records and permissions unchanged.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK; THROW;
END CATCH;
