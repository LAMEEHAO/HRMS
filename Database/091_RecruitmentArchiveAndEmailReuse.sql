-- Additive only. Archive is separate from deleted_at so headcount and links remain intact.
SET XACT_ABORT ON;
DECLARE @table sysname;
DECLARE archive_tables CURSOR LOCAL FAST_FORWARD FOR SELECT name FROM (VALUES
 ('job_requisitions'),('job_vacancies'),('job_applications'),('applicant_fill_up_forms'),
 ('application_interviews'),('job_offers'),('onboarding_cases')) x(name);
OPEN archive_tables; FETCH NEXT FROM archive_tables INTO @table;
WHILE @@FETCH_STATUS=0
BEGIN
 IF OBJECT_ID('dbo.'+@table,'U') IS NULL THROW 51000, 'Existing recruitment table is missing; migration stopped.',1;
 IF COL_LENGTH('dbo.'+@table,'archived_at') IS NULL EXEC('ALTER TABLE dbo.'+@table+' ADD archived_at datetimeoffset NULL');
 IF COL_LENGTH('dbo.'+@table,'archived_by') IS NULL EXEC('ALTER TABLE dbo.'+@table+' ADD archived_by bigint NULL');
 IF COL_LENGTH('dbo.'+@table,'archive_reason') IS NULL EXEC('ALTER TABLE dbo.'+@table+' ADD archive_reason nvarchar(1000) NULL');
 FETCH NEXT FROM archive_tables INTO @table;
END;
CLOSE archive_tables; DEALLOCATE archive_tables;
IF OBJECT_ID('dbo.recruitment_candidate_identities','U') IS NULL
BEGIN
 CREATE TABLE dbo.recruitment_candidate_identities (
  Id bigint IDENTITY PRIMARY KEY, CompanyId bigint NOT NULL, NormalizedEmail nvarchar(320) NOT NULL,
  EmailVerifiedAt datetimeoffset NULL, CreatedAt datetimeoffset NOT NULL,
  CONSTRAINT FK_recruitment_candidate_identity_company FOREIGN KEY(CompanyId) REFERENCES dbo.companies(id));
 CREATE UNIQUE INDEX IX_recruitment_candidate_identities_CompanyId_NormalizedEmail ON dbo.recruitment_candidate_identities(CompanyId,NormalizedEmail);
END;
IF COL_LENGTH('dbo.job_applications','candidate_identity_id') IS NULL ALTER TABLE dbo.job_applications ADD candidate_identity_id bigint NULL;
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_job_applications_candidate_identity')
 ALTER TABLE dbo.job_applications ADD CONSTRAINT FK_job_applications_candidate_identity FOREIGN KEY(candidate_identity_id) REFERENCES dbo.recruitment_candidate_identities(Id);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.job_applications') AND name='IX_job_applications_candidate_identity_id')
 CREATE INDEX IX_job_applications_candidate_identity_id ON dbo.job_applications(candidate_identity_id);
IF OBJECT_ID('dbo.recruitment_email_verifications','U') IS NULL
BEGIN
 CREATE TABLE dbo.recruitment_email_verifications (
  Id bigint IDENTITY PRIMARY KEY, CompanyId bigint NOT NULL, VacancyId bigint NOT NULL,
  NormalizedEmail nvarchar(320) NOT NULL, TokenHash binary(32) NOT NULL, EncryptedRequest varbinary(max) NOT NULL,
  CreatedAt datetimeoffset NOT NULL, ExpiresAt datetimeoffset NOT NULL, ConsumedAt datetimeoffset NULL,
  RevokedAt datetimeoffset NULL, RowVersion rowversion NOT NULL,
  CONSTRAINT FK_recruitment_email_verification_company FOREIGN KEY(CompanyId) REFERENCES dbo.companies(id),
  CONSTRAINT FK_recruitment_email_verification_vacancy FOREIGN KEY(VacancyId) REFERENCES dbo.job_vacancies(id));
 CREATE UNIQUE INDEX IX_recruitment_email_verifications_TokenHash ON dbo.recruitment_email_verifications(TokenHash);
 CREATE INDEX IX_recruitment_email_verifications_CompanyId_VacancyId_NormalizedEmail_CreatedAt ON dbo.recruitment_email_verifications(CompanyId,VacancyId,NormalizedEmail,CreatedAt);
END;
-- No candidate backfill, permission changes, login constraints, or record deletion.
