/* Manual additive migration. Same user-approved connection:
 EXEC sys.sp_set_session_context @key=N'ApproveProfileImages',@value=1;
 Only creates the image store. Does not replace photos/logos, backfill data or change accounts/grants. */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveProfileImages')),0)<>1 THROW 55800,'Explicit Profile Images deployment approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 55801,'Unexpected database. Verify the deployment target.',1;
IF OBJECT_ID('dbo.companies','U') IS NULL OR OBJECT_ID('dbo.employees','U') IS NULL OR OBJECT_ID('dbo.users','U') IS NULL
 OR COL_LENGTH('dbo.employees','photo_url') IS NULL OR COL_LENGTH('dbo.companies','logo_url') IS NULL THROW 55802,'Existing company/employee picture fields are required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 IF OBJECT_ID('dbo.profile_images','U') IS NULL
 BEGIN
  CREATE TABLE dbo.profile_images(
   id uniqueidentifier NOT NULL CONSTRAINT PK_profile_images PRIMARY KEY,
   company_id bigint NOT NULL, employee_id bigint NULL, kind nvarchar(10) NOT NULL,
   content varbinary(max) NOT NULL, width int NOT NULL, height int NOT NULL,
   created_at datetimeoffset NOT NULL, created_by bigint NOT NULL,
   CONSTRAINT FK_profile_images_company FOREIGN KEY(company_id) REFERENCES dbo.companies(id),
   CONSTRAINT FK_profile_images_employee FOREIGN KEY(employee_id) REFERENCES dbo.employees(id),
   CONSTRAINT FK_profile_images_actor FOREIGN KEY(created_by) REFERENCES dbo.users(id),
   CONSTRAINT CK_profile_images_owner CHECK((kind=N'EMPLOYEE' AND employee_id IS NOT NULL) OR (kind=N'COMPANY' AND employee_id IS NULL)),
   CONSTRAINT CK_profile_images_size CHECK(DATALENGTH(content) BETWEEN 1 AND 2200000 AND width BETWEEN 32 AND 1024 AND height BETWEEN 32 AND 768)
  );
  CREATE INDEX IX_profile_images_owner_created ON dbo.profile_images(company_id,employee_id,created_at);
  CREATE INDEX IX_profile_images_actor_created ON dbo.profile_images(created_by,created_at);
 END;
 COMMIT TRANSACTION;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;
