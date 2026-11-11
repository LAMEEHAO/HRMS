/*
    HQ HRMS - Verify Migration 165: Clean Up Redundant and Dead-Code Access Rights in Recruitment
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

-- 1. Verify actions are retired
IF EXISTS (
    SELECT 1 FROM dbo.module_actions
    WHERE action_code IN ('candidates.archive', 'vacancies.close', 'offers.send', 'offers.approve')
      AND is_active = 1
      AND deleted_at IS NULL
)
BEGIN
    THROW 55999, 'Expected unused recruitment actions to be retired.', 1;
END

-- 2. Verify column flags on Vacancies
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_VACANCIES'
      AND (supports_approve = 1 OR supports_delete = 1 OR supports_export = 1)
)
BEGIN
    THROW 55999, 'Expected unsupported columns on RECRUITMENT_VACANCIES to be 0.', 1;
END

-- 3. Verify column flags on Candidates
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_CANDIDATES'
      AND (supports_approve = 1 OR supports_delete = 1 OR supports_export = 1)
)
BEGIN
    THROW 55999, 'Expected unsupported columns on RECRUITMENT_CANDIDATES to be 0.', 1;
END

-- 4. Verify column flags on Interviews
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_INTERVIEWS'
      AND (supports_approve = 1 OR supports_delete = 1 OR supports_export = 1)
)
BEGIN
    THROW 55999, 'Expected unsupported columns on RECRUITMENT_INTERVIEWS to be 0.', 1;
END

-- 5. Verify column flags on Offers
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_OFFERS'
      AND (supports_approve = 1 OR supports_delete = 1 OR supports_export = 1)
)
BEGIN
    THROW 55999, 'Expected unsupported columns on RECRUITMENT_OFFERS to be 0.', 1;
END

-- 6. Verify column flags on Requisitions
IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_REQUISITIONS'
      AND (supports_approve = 1 OR supports_export = 1)
)
BEGIN
    THROW 55999, 'Expected unsupported columns on RECRUITMENT_REQUISITIONS to be 0.', 1;
END

PRINT 'Migration 166 verification passed: recruitment access rights cleanly configured.';
