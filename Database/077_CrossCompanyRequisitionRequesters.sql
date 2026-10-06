/* Allow company-authorized users to request headcount without inventing an employee identity in each assigned company. Safe to re-run. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55420, 'Expected HRMS database.', 1;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.job_requisitions', N'U') IS NULL
    THROW 55421, 'dbo.job_requisitions is missing.', 1;

IF EXISTS
(
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.job_requisitions')
      AND name = N'requested_by_employee_id'
      AND is_nullable = 0
)
    ALTER TABLE dbo.job_requisitions ALTER COLUMN requested_by_employee_id bigint NULL;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_CROSS_COMPANY_REQUESTERS_V1')
    INSERT dbo.hrms_setup_versions(version_key, applied_at)
    VALUES ('RECRUITMENT_CROSS_COMPANY_REQUESTERS_V1', SYSUTCDATETIME());

COMMIT TRANSACTION;

PRINT 'Cross-company requisition requesters are enabled.';
