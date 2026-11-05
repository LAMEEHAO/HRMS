/*
    HQ HRMS - Migration 163: Retire requisitions.hr_review Action
    - Requisition review authority is configured directly via Requisition Approval Setup
      (Two-Step User Group Approval) rather than an action permission checkbox.
    - Retires the redundant requisitions.hr_review action from dbo.module_actions so it no
      longer appears under Requisitions in Access Right Setup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

BEGIN TRANSACTION;

UPDATE dbo.module_actions
SET is_active = 0,
    deleted_at = SYSUTCDATETIME()
WHERE action_code = 'requisitions.hr_review'
  AND deleted_at IS NULL;

COMMIT TRANSACTION;
PRINT 'Migration 163: requisitions.hr_review action retired successfully.';
