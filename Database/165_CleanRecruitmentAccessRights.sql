/*
    HQ HRMS - Migration 165: Clean Up Redundant and Dead-Code Access Rights in Recruitment
    
    1. Retire unused / dead-code module actions in dbo.module_actions:
       - candidates.archive (unused in UI/backend)
       - vacancies.close (unused in UI/backend)
       - offers.send (unused in UI/backend)
       - offers.approve (offer approvals are controlled via Offer Approval Setup)
       
    2. Disable non-applicable standard operation columns in dbo.modules:
       - RECRUITMENT_VACANCIES: supports_approve = 0, supports_delete = 0, supports_export = 0
       - RECRUITMENT_CANDIDATES: supports_approve = 0, supports_delete = 0, supports_export = 0
       - RECRUITMENT_INTERVIEWS: supports_approve = 0, supports_delete = 0, supports_export = 0
       - RECRUITMENT_OFFERS: supports_approve = 0, supports_delete = 0, supports_export = 0
       - RECRUITMENT_REQUISITIONS: supports_approve = 0, supports_export = 0
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

BEGIN TRANSACTION;

-- 1. Retire dead-code / bypassed actions
UPDATE dbo.module_actions
SET is_active = 0,
    deleted_at = SYSUTCDATETIME()
WHERE action_code IN (
    'candidates.archive',
    'vacancies.close',
    'offers.send',
    'offers.approve'
) AND deleted_at IS NULL;

-- 2. Clean up unsupported columns on Vacancies
UPDATE dbo.modules
SET supports_approve = 0,
    supports_delete = 0,
    supports_export = 0,
    updated_at = SYSUTCDATETIME()
WHERE module_code = 'RECRUITMENT_VACANCIES';

-- 3. Clean up unsupported columns on Candidates
UPDATE dbo.modules
SET supports_approve = 0,
    supports_delete = 0,
    supports_export = 0,
    updated_at = SYSUTCDATETIME()
WHERE module_code = 'RECRUITMENT_CANDIDATES';

-- 4. Clean up unsupported columns on Interviews
UPDATE dbo.modules
SET supports_approve = 0,
    supports_delete = 0,
    supports_export = 0,
    updated_at = SYSUTCDATETIME()
WHERE module_code = 'RECRUITMENT_INTERVIEWS';

-- 5. Clean up unsupported columns on Job Offers
UPDATE dbo.modules
SET supports_approve = 0,
    supports_delete = 0,
    supports_export = 0,
    updated_at = SYSUTCDATETIME()
WHERE module_code = 'RECRUITMENT_OFFERS';

-- 6. Clean up unsupported columns on Requisitions
UPDATE dbo.modules
SET supports_approve = 0,
    supports_export = 0,
    updated_at = SYSUTCDATETIME()
WHERE module_code = 'RECRUITMENT_REQUISITIONS';

COMMIT TRANSACTION;
PRINT 'Migration 165 applied successfully: redundant recruitment access rights cleaned up.';
