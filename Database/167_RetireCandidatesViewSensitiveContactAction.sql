/*
    HQ HRMS - Migration 167: Retire candidates.view_sensitive_contact Action
    - Unifies sensitive candidate data access into the standard module-level Sensitive permission.
    - Retires the candidates.view_sensitive_contact action from dbo.module_actions so only
      the standard Sensitive column checkbox appears for Candidates in Access Right Setup.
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
WHERE action_code = 'candidates.view_sensitive_contact'
  AND deleted_at IS NULL;

COMMIT TRANSACTION;
PRINT 'Migration 167 applied successfully: candidates.view_sensitive_contact action retired.';
