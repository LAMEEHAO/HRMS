/*
    HQ HRMS - Verify Migration 163: Retire requisitions.hr_review Action
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF EXISTS (
    SELECT 1 FROM dbo.module_actions
    WHERE action_code = 'requisitions.hr_review'
      AND is_active = 1
      AND deleted_at IS NULL
)
BEGIN
    THROW 55998, 'Expected requisitions.hr_review action to be retired (inactive / deleted).', 1;
END

PRINT 'Migration 164 verification passed: requisitions.hr_review action retired.';
