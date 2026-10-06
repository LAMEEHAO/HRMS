-- Required by the existing PasswordResetService reused for recruitment welcome links.
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.password_reset_tokens','U') IS NULL THROW 55264,'Run AuthenticationSupport before recruitment welcome setup.',1;
IF COL_LENGTH('dbo.password_reset_tokens','created_at') IS NULL ALTER TABLE dbo.password_reset_tokens ADD created_at datetimeoffset NOT NULL CONSTRAINT DF_recruitment_reset_created DEFAULT SYSDATETIMEOFFSET();
IF COL_LENGTH('dbo.password_reset_tokens','updated_at') IS NULL ALTER TABLE dbo.password_reset_tokens ADD updated_at datetimeoffset NOT NULL CONSTRAINT DF_recruitment_reset_updated DEFAULT SYSDATETIMEOFFSET();
IF COL_LENGTH('dbo.password_reset_tokens','deleted_at') IS NULL ALTER TABLE dbo.password_reset_tokens ADD deleted_at datetimeoffset NULL;
COMMIT;
