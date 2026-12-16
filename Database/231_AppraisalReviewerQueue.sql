/* Move the existing reviewer pages together. Their IDs and grants are retained. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56910, 'Unexpected database.', 1;

DECLARE @parent bigint = (
    SELECT id FROM dbo.modules
    WHERE module_code = 'APPRAISAL' AND module_type = 'GROUP' AND deleted_at IS NULL
);
IF @parent IS NULL OR NOT EXISTS (
    SELECT 1 FROM dbo.modules WHERE route_slug = 'team-appraisals' AND deleted_at IS NULL
)
    THROW 56911, 'The appraisal module or reviewer queue is missing.', 1;

UPDATE dbo.modules
SET parent_module_id = @parent,
    module_name = CASE route_slug
        WHEN 'team-appraisals' THEN N'Assigned to Me'
        WHEN 'review-subordinates' THEN N'Review tasks'
        ELSE N'Team Scorecards'
    END,
    updated_at = SYSDATETIMEOFFSET()
WHERE route_slug IN ('team-appraisals', 'review-subordinates', 'team-scorecards')
  AND deleted_at IS NULL;
