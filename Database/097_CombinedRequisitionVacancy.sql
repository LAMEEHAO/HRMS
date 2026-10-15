/* Opt-in only. Existing records and relationships are retained. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55970, 'Expected HRMS or a disposable HRMS test database.', 1;
IF ISNULL(TRY_CONVERT(int, SESSION_CONTEXT(N'HRMS_CombinedRequisitionApproved')), 0) <> 1
    THROW 55971, 'Explicit approval is required for the combined requisition schema.', 1;

BEGIN TRANSACTION;
-- Nullable only for incomplete drafts. Submission validates position, department and reason.
ALTER TABLE dbo.job_requisitions ALTER COLUMN department_id bigint NULL;
ALTER TABLE dbo.job_requisitions ALTER COLUMN position_id bigint NULL;
ALTER TABLE dbo.job_requisitions ALTER COLUMN reason_id bigint NULL;
IF OBJECT_ID(N'dbo.requisition_vacancy_drafts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.requisition_vacancy_drafts (
        requisition_id bigint NOT NULL PRIMARY KEY REFERENCES dbo.job_requisitions(id),
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        created_by bigint NOT NULL REFERENCES dbo.users(id),
        creation_key uniqueidentifier NOT NULL,
        details_ciphertext varbinary(max) NOT NULL,
        salary_completed_by bigint NULL REFERENCES dbo.users(id),
        salary_completed_at datetimeoffset NULL,
        updated_at datetimeoffset NOT NULL,
        row_version rowversion NOT NULL,
        CONSTRAINT CK_requisition_vacancy_salary_completion CHECK (
            (salary_completed_by IS NULL AND salary_completed_at IS NULL)
            OR (salary_completed_by IS NOT NULL AND salary_completed_at IS NOT NULL))
    );
    CREATE UNIQUE INDEX UX_requisition_vacancy_creation
        ON dbo.requisition_vacancy_drafts(company_id, created_by, creation_key);
END;
IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NOT NULL
    EXEC(N'IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = ''COMBINED_REQUISITION_VACANCY_V1'')
        INSERT dbo.hrms_setup_versions(version_key, applied_at) VALUES (''COMBINED_REQUISITION_VACANCY_V1'', SYSUTCDATETIME());');
COMMIT TRANSACTION;
