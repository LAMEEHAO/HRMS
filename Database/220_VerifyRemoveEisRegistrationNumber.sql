SET NOCOUNT ON;
IF COL_LENGTH(N'dbo.employee_statutory_profiles', N'encrypted_eis_no') IS NOT NULL
    THROW 56219, 'dbo.employee_statutory_profiles.encrypted_eis_no was not removed.', 1;
IF COL_LENGTH(N'dbo.applicant_statutory_info', N'encrypted_eis_no') IS NOT NULL
    THROW 56220, 'dbo.applicant_statutory_info.encrypted_eis_no was not removed.', 1;
IF COL_LENGTH(N'dbo.employee_statutory_profiles', N'encrypted_socso_no') IS NULL
   OR COL_LENGTH(N'dbo.applicant_statutory_info', N'encrypted_socso_no') IS NULL
    THROW 56221, 'Required encrypted_socso_no column is missing.', 1;
PRINT 'Verified EIS registration number removal.';
GO
