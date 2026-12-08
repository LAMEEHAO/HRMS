SET NOCOUNT ON;
IF COL_LENGTH(N'dbo.employee_personal_profiles', N'encrypted_passport_no') IS NULL
    THROW 56221, 'dbo.employee_personal_profiles.encrypted_passport_no is missing.', 1;
IF COL_LENGTH(N'dbo.employee_personal_profiles', N'passport_no_blind_index') IS NULL
    THROW 56222, 'dbo.employee_personal_profiles.passport_no_blind_index is missing.', 1;
IF COL_LENGTH(N'dbo.applicant_personal_details', N'encrypted_passport_no') IS NULL
    THROW 56223, 'dbo.applicant_personal_details.encrypted_passport_no is missing.', 1;
IF COL_LENGTH(N'dbo.applicant_personal_details', N'passport_no_blind_index') IS NULL
    THROW 56224, 'dbo.applicant_personal_details.passport_no_blind_index is missing.', 1;
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.employee_personal_profiles')
      AND name = N'IX_employee_personal_profiles_passport_blind_index'
)
   OR NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE object_id = OBJECT_ID(N'dbo.applicant_personal_details')
      AND name = N'IX_applicant_personal_details_passport_blind_index'
)
    THROW 56225, 'Passport blind-index filtered indexes are missing.', 1;
PRINT 'Verified split IC and Passport schema and indexes.';
GO
