SET NOCOUNT ON;

IF COL_LENGTH('dbo.applicant_statutory_info', 'bank_id') IS NULL
    OR COL_LENGTH('dbo.applicant_statutory_info', 'account_holder_name') IS NULL
    OR COL_LENGTH('dbo.applicant_statutory_info', 'encrypted_bank_account_no') IS NULL
    OR COL_LENGTH('dbo.applicant_statutory_info', 'bank_account_no_last4') IS NULL
    OR COL_LENGTH('dbo.applicant_statutory_info', 'prehire_submitted_at') IS NULL
    THROW 56105, 'Verification failed: dbo.applicant_statutory_info is missing pre-hire columns.', 1;

IF OBJECT_ID('dbo.applicant_dependents', 'U') IS NULL
    THROW 56106, 'Verification failed: dbo.applicant_dependents table is missing.', 1;

IF COL_LENGTH('dbo.onboarding_cases', 'dependants_reviewed') IS NULL
    THROW 56107, 'Verification failed: dbo.onboarding_cases.dependants_reviewed column is missing.', 1;

PRINT 'Verification 106: 3-Step Pre-Hire and Onboarding schema verified.';
