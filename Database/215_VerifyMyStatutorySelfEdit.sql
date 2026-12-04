/* Verify that MY_STATUTORY_INFORMATION supports self-service editing and the migration version key is recorded. */
SET NOCOUNT ON;

IF EXISTS (
    SELECT 1
    FROM dbo.modules m
    WHERE m.module_code = 'MY_STATUTORY_INFORMATION'
      AND m.is_active = 1
      AND m.deleted_at IS NULL
      AND m.supports_edit = 0
)
    THROW 57110, N'MY_STATUTORY_INFORMATION is active but supports_edit is still 0.', 1;

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM dbo.hrms_setup_versions
       WHERE version_key = 'MY_STATUTORY_SELF_EDIT_V1'
   )
    THROW 57111, N'MY_STATUTORY_SELF_EDIT_V1 version key is missing from dbo.hrms_setup_versions.', 1;

PRINT 'Verification 215 passed: MY_STATUTORY_INFORMATION supports_edit and setup version verified.';
