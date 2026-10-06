SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
-- Extend only the existing counter allowlist; retain its locking and numbering behavior.
DECLARE @definition nvarchar(max)=OBJECT_DEFINITION(OBJECT_ID('dbo.sp_next_hrms_business_number'));
IF @definition IS NULL THROW 55260,'Business number procedure missing.',1;
IF @definition NOT LIKE '%REQUISITION_NO%'
BEGIN
 IF CHARINDEX('''VACANCY_CODE'')',@definition)=0 THROW 55261,'Unexpected business-number procedure; manual review required.',1;
 SET @definition=REPLACE(@definition,'''VACANCY_CODE'')','''VACANCY_CODE'',''REQUISITION_NO'')');
 SET @definition=REPLACE(@definition,'CREATE PROCEDURE','ALTER PROCEDURE');
 EXEC sp_executesql @definition;
END;
IF COL_LENGTH('dbo.application_interviewers','deleted_at') IS NULL ALTER TABLE dbo.application_interviewers ADD deleted_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviewers','updated_at') IS NULL ALTER TABLE dbo.application_interviewers ADD updated_at datetimeoffset NULL;
IF COL_LENGTH('dbo.application_interviewers','updated_by') IS NULL ALTER TABLE dbo.application_interviewers ADD updated_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.application_interviewers','created_by') IS NULL ALTER TABLE dbo.application_interviewers ADD created_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.application_interviewers','row_version') IS NULL ALTER TABLE dbo.application_interviewers ADD row_version rowversion;
COMMIT;
