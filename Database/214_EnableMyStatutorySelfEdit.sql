/* Enable self-service editing on Statutory Information (MY_STATUTORY_INFORMATION).
   Safe to re-run: enables module supports_edit and grants can_edit once per version key
   so subsequent explicit revocations in Access Right Setup are preserved. */
SET XACT_ABORT ON;
SET NOCOUNT ON;

BEGIN TRANSACTION;

UPDATE m
SET m.supports_edit = 1,
    m.updated_at = SYSDATETIMEOFFSET()
FROM dbo.modules m
WHERE m.module_code = 'MY_STATUTORY_INFORMATION'
  AND m.deleted_at IS NULL
  AND m.supports_edit = 0;

IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM dbo.hrms_setup_versions
       WHERE version_key = 'MY_STATUTORY_SELF_EDIT_V1'
   )
BEGIN
    UPDATE p
    SET p.can_edit = 1
    FROM dbo.role_module_permissions p
    INNER JOIN dbo.modules m
        ON m.id = p.module_id
    WHERE m.module_code = 'MY_STATUTORY_INFORMATION'
      AND m.deleted_at IS NULL
      AND p.can_view = 1
      AND p.can_edit = 0;

    INSERT INTO dbo.hrms_setup_versions (version_key)
    VALUES ('MY_STATUTORY_SELF_EDIT_V1');
END;

COMMIT TRANSACTION;
