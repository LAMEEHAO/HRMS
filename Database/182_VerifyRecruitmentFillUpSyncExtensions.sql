/* Read-only verification for Recruitment Fill-Up Sync Extensions. */
SET NOCOUNT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55470, 'Expected HRMS or HRMS_Tests database.', 1;

-- Verify columns
IF COL_LENGTH('dbo.job_applications', 'availability_date') IS NULL
    THROW 55471, 'job_applications.availability_date is missing.', 1;

IF COL_LENGTH('dbo.applicant_references', 'occupation') IS NULL OR COL_LENGTH('dbo.applicant_references', 'years_known') IS NULL
    THROW 55472, 'applicant_references occupation or years_known column is missing.', 1;

IF COL_LENGTH('dbo.applicant_employment_history', 'commencing_salary') IS NULL
    THROW 55473, 'applicant_employment_history.commencing_salary is missing.', 1;

IF COL_LENGTH('dbo.employee_employment_history', 'commencing_salary') IS NULL
    THROW 55474, 'employee_employment_history.commencing_salary is missing.', 1;

IF COL_LENGTH('dbo.applicant_personal_details', 'place_of_birth') IS NULL
    THROW 55475, 'applicant_personal_details.place_of_birth is missing.', 1;

IF COL_LENGTH('dbo.employee_personal_profiles', 'place_of_birth') IS NULL
    THROW 55476, 'employee_personal_profiles.place_of_birth is missing.', 1;

IF COL_LENGTH('dbo.applicant_personal_details', 'academic_honors') IS NULL
    THROW 55482, 'applicant_personal_details.academic_honors is missing.', 1;

IF COL_LENGTH('dbo.employee_personal_profiles', 'academic_honors') IS NULL
    THROW 55483, 'employee_personal_profiles.academic_honors is missing.', 1;

IF COL_LENGTH('dbo.applicant_education', 'honors_awards') IS NULL
    THROW 55477, 'applicant_education.honors_awards is missing.', 1;

IF COL_LENGTH('dbo.employee_education', 'honors_awards') IS NULL
    THROW 55478, 'employee_education.honors_awards is missing.', 1;

-- Verify tables and sequences
IF OBJECT_ID('dbo.employee_languages', 'U') IS NULL OR OBJECT_ID('dbo.seq_employee_languages', 'SO') IS NULL
    THROW 55479, 'employee_languages table or sequence is missing.', 1;

IF OBJECT_ID('dbo.employee_professional_memberships', 'U') IS NULL OR OBJECT_ID('dbo.seq_employee_professional_memberships', 'SO') IS NULL
    THROW 55480, 'employee_professional_memberships table or sequence is missing.', 1;

IF OBJECT_ID('dbo.employee_conflicts_of_interest', 'U') IS NULL OR OBJECT_ID('dbo.seq_employee_conflicts_of_interest', 'SO') IS NULL
    THROW 55481, 'employee_conflicts_of_interest table or sequence is missing.', 1;

PRINT 'Recruitment fill-up sync extensions verified successfully.';
