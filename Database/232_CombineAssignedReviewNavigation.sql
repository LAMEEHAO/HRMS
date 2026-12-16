/* Consolidate reviewer navigation while retaining the existing permission boundaries. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56920, 'Unexpected database.', 1;

DECLARE @parent bigint = (
    SELECT id FROM dbo.modules
    WHERE module_code = 'APPRAISAL' AND module_type = 'GROUP' AND deleted_at IS NULL
);
IF @parent IS NULL
    THROW 56921, 'KPI and Appraisal module is missing.', 1;

UPDATE dbo.modules
SET parent_module_id = @parent,
    module_name = CASE route_slug
        WHEN 'assigned-360-reviews' THEN N'360° Feedback'
        ELSE N'Peer Feedback'
    END,
    updated_at = SYSDATETIMEOFFSET()
WHERE route_slug IN ('assigned-peer-reviews', 'assigned-360-reviews')
  AND deleted_at IS NULL;
