/* Split NRIC / IC and Passport number into separate encrypted columns while keeping
   legacy encrypted_nric_or_passport / nric_or_passport_blind_index for NRIC / IC.
   Safe to re-run (idempotent). */
SET XACT_ABORT ON;
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;

IF OBJECT_ID(N'dbo.employee_personal_profiles', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.employee_personal_profiles', N'encrypted_passport_no') IS NULL
        ALTER TABLE dbo.employee_personal_profiles ADD encrypted_passport_no varbinary(max) NULL;

    IF COL_LENGTH(N'dbo.employee_personal_profiles', N'passport_no_blind_index') IS NULL
        ALTER TABLE dbo.employee_personal_profiles ADD passport_no_blind_index varbinary(64) NULL;
END;

IF OBJECT_ID(N'dbo.applicant_personal_details', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.applicant_personal_details', N'encrypted_passport_no') IS NULL
        ALTER TABLE dbo.applicant_personal_details ADD encrypted_passport_no varbinary(max) NULL;

    IF COL_LENGTH(N'dbo.applicant_personal_details', N'passport_no_blind_index') IS NULL
        ALTER TABLE dbo.applicant_personal_details ADD passport_no_blind_index varbinary(64) NULL;
END;
GO

SET XACT_ABORT ON;
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;

IF OBJECT_ID(N'dbo.employee_personal_profiles', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.employee_personal_profiles', N'passport_no_blind_index') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.indexes
       WHERE object_id = OBJECT_ID(N'dbo.employee_personal_profiles')
         AND name = N'IX_employee_personal_profiles_passport_blind_index'
   )
BEGIN
    CREATE NONCLUSTERED INDEX [IX_employee_personal_profiles_passport_blind_index]
        ON [dbo].[employee_personal_profiles] ([passport_no_blind_index] ASC)
        WHERE ([passport_no_blind_index] IS NOT NULL);
END;

IF OBJECT_ID(N'dbo.applicant_personal_details', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.applicant_personal_details', N'passport_no_blind_index') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.indexes
       WHERE object_id = OBJECT_ID(N'dbo.applicant_personal_details')
         AND name = N'IX_applicant_personal_details_passport_blind_index'
   )
BEGIN
    CREATE NONCLUSTERED INDEX [IX_applicant_personal_details_passport_blind_index]
        ON [dbo].[applicant_personal_details] ([passport_no_blind_index] ASC)
        WHERE ([passport_no_blind_index] IS NOT NULL);
END;

PRINT 'Added separate encrypted_passport_no and passport_no_blind_index columns and indexes.';
GO
