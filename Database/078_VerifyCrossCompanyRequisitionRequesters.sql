/* Read-only verification for permission-based requisition creation across assigned companies. */
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS'
    THROW 55430, 'Expected HRMS database.', 1;

IF NOT EXISTS
(
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.job_requisitions')
      AND name = N'requested_by_employee_id'
      AND is_nullable = 1
)
    THROW 55431, 'job_requisitions.requested_by_employee_id must allow NULL for authorized non-employee users.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_CROSS_COMPANY_REQUESTERS_V1')
    THROW 55432, 'Cross-company requisition requester setup marker is missing.', 1;

PRINT 'Cross-company requisition requester support verified.';
