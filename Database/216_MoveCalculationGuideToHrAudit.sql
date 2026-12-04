SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

DECLARE @parentId bigint = (
    SELECT id FROM dbo.modules WHERE module_code = 'APPRAISAL_HR_AUDIT' AND deleted_at IS NULL
);
DECLARE @auditOrder int = (
    SELECT sort_order FROM dbo.modules
    WHERE module_code = 'APPRAISAL_AUDIT_TRAIL' AND parent_module_id = @parentId AND deleted_at IS NULL
);

IF @auditOrder IS NOT NULL
BEGIN
    UPDATE dbo.modules
    SET parent_module_id = @parentId, sort_order = @auditOrder - 1, updated_at = SYSDATETIMEOFFSET()
    WHERE module_code = 'CALCULATION_GUIDE' AND deleted_at IS NULL
      AND (parent_module_id IS NULL OR parent_module_id <> @parentId OR sort_order <> @auditOrder - 1);
END;

COMMIT TRANSACTION;
