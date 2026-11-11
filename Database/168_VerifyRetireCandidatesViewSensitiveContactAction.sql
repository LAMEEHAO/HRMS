/*
    HQ HRMS - Verify Migration 167: Retire candidates.view_sensitive_contact Action
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF EXISTS (
    SELECT 1 FROM dbo.module_actions
    WHERE action_code = 'candidates.view_sensitive_contact'
      AND is_active = 1
      AND deleted_at IS NULL
)
BEGIN
    THROW 55999, 'Expected candidates.view_sensitive_contact action to be retired.', 1;
END

PRINT 'Migration 168 verification passed: candidates.view_sensitive_contact action retired.';
