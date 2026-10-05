SET NOCOUNT ON;
IF NOT EXISTS(SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_MANAGER_ACCESS_V2')
 THROW 55269,'Recruitment manager access upgrade is missing.',1;
-- Saved rights may subsequently be revoked by the administrator; do not enforce defaults forever.
PRINT 'Recruitment manager default-access upgrade verified.';
