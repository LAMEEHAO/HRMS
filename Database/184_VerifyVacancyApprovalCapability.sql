/* Verification for Migration 183. Read-only. */
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF EXISTS (
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_VACANCIES'
      AND supports_approve = 0
)
    THROW 56903, 'RECRUITMENT_VACANCIES supports_approve is 0.', 1;

PRINT 'Migration 184 verification passed: RECRUITMENT_VACANCIES supports_approve is 1.';
