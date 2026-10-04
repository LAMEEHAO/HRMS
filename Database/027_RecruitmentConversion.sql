SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.applicant_personal_details','passport_expiry_date') IS NULL ALTER TABLE dbo.applicant_personal_details ADD passport_expiry_date date NULL;
IF COL_LENGTH('dbo.applicant_personal_details','work_pass_type') IS NULL ALTER TABLE dbo.applicant_personal_details ADD work_pass_type nvarchar(100) NULL;
IF COL_LENGTH('dbo.applicant_personal_details','work_pass_expiry_date') IS NULL ALTER TABLE dbo.applicant_personal_details ADD work_pass_expiry_date date NULL;
IF COL_LENGTH('dbo.applicant_personal_details','address_city') IS NULL ALTER TABLE dbo.applicant_personal_details ADD address_city nvarchar(100) NULL;
IF COL_LENGTH('dbo.applicant_personal_details','address_postcode') IS NULL ALTER TABLE dbo.applicant_personal_details ADD address_postcode varchar(20) NULL;
IF COL_LENGTH('dbo.applicant_personal_details','address_state') IS NULL ALTER TABLE dbo.applicant_personal_details ADD address_state nvarchar(100) NULL;
IF COL_LENGTH('dbo.applicant_personal_details','address_country') IS NULL ALTER TABLE dbo.applicant_personal_details ADD address_country nvarchar(100) NULL;
IF COL_LENGTH('dbo.applicant_statutory_info','encrypted_eis_no') IS NULL ALTER TABLE dbo.applicant_statutory_info ADD encrypted_eis_no varbinary(max) NULL;
IF COL_LENGTH('dbo.applicant_statutory_info','tax_residency_id') IS NULL ALTER TABLE dbo.applicant_statutory_info ADD tax_residency_id bigint NULL REFERENCES dbo.reference_values(id);
IF COL_LENGTH('dbo.employee_personal_profiles','work_pass_type') IS NULL ALTER TABLE dbo.employee_personal_profiles ADD work_pass_type nvarchar(100) NULL;
IF COL_LENGTH('dbo.employee_personal_profiles','work_pass_expiry_date') IS NULL ALTER TABLE dbo.employee_personal_profiles ADD work_pass_expiry_date date NULL;
IF NOT EXISTS(SELECT 1 FROM sys.sequences WHERE name='seq_employee_education' AND schema_id=SCHEMA_ID('dbo')) CREATE SEQUENCE dbo.seq_employee_education AS bigint START WITH 1;
IF NOT EXISTS(SELECT 1 FROM sys.sequences WHERE name='seq_employee_employment_history' AND schema_id=SCHEMA_ID('dbo')) CREATE SEQUENCE dbo.seq_employee_employment_history AS bigint START WITH 1;
IF OBJECT_ID('dbo.employee_education','U') IS NULL
CREATE TABLE dbo.employee_education (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_employee_education) PRIMARY KEY,
 employee_id bigint NOT NULL REFERENCES dbo.employees(id), source_applicant_education_id bigint NULL REFERENCES dbo.applicant_education(id),
 education_level_id bigint NOT NULL REFERENCES dbo.reference_values(id), institution nvarchar(300) NOT NULL,
 field_of_study nvarchar(300) NULL,grade_or_cgpa varchar(50) NULL,start_year int NULL,end_year int NULL,
 created_at datetimeoffset NOT NULL,updated_at datetimeoffset NULL,created_by bigint NULL REFERENCES dbo.users(id),updated_by bigint NULL REFERENCES dbo.users(id),
 row_version rowversion NOT NULL,deleted_at datetimeoffset NULL,
 CONSTRAINT CK_employee_education_years CHECK (end_year IS NULL OR start_year IS NULL OR end_year>=start_year));
IF OBJECT_ID('dbo.employee_employment_history','U') IS NULL
CREATE TABLE dbo.employee_employment_history (
 id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_employee_employment_history) PRIMARY KEY,
 employee_id bigint NOT NULL REFERENCES dbo.employees(id), source_applicant_employment_history_id bigint NULL REFERENCES dbo.applicant_employment_history(id),
 company_name nvarchar(300) NOT NULL,position nvarchar(200) NOT NULL,start_date date NULL,end_date date NULL,last_salary decimal(14,2) NULL,reason_for_leaving nvarchar(500) NULL,
 created_at datetimeoffset NOT NULL,updated_at datetimeoffset NULL,created_by bigint NULL REFERENCES dbo.users(id),updated_by bigint NULL REFERENCES dbo.users(id),
 row_version rowversion NOT NULL,deleted_at datetimeoffset NULL,
 CONSTRAINT CK_employee_employment_dates CHECK(end_date IS NULL OR start_date IS NULL OR end_date>=start_date));
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employee_education') AND name='UX_employee_education_source')
 CREATE UNIQUE INDEX UX_employee_education_source ON dbo.employee_education(employee_id,source_applicant_education_id) WHERE source_applicant_education_id IS NOT NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employee_employment_history') AND name='UX_employee_employment_source')
 CREATE UNIQUE INDEX UX_employee_employment_source ON dbo.employee_employment_history(employee_id,source_applicant_employment_history_id) WHERE source_applicant_employment_history_id IS NOT NULL;
COMMIT;
GO
