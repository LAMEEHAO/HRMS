/* Recruitment Fill-Up Sync Extensions: Stage 1 and Stage 2 sync fields and employee tables. Safe to re-run. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55460, 'Expected HRMS or HRMS_Tests database.', 1;

BEGIN TRANSACTION;

-- Stage 1: Add availability_date to job_applications
IF COL_LENGTH('dbo.job_applications', 'availability_date') IS NULL
    ALTER TABLE dbo.job_applications ADD availability_date date NULL;

-- Stage 1: Add occupation and years_known to applicant_references
IF COL_LENGTH('dbo.applicant_references', 'occupation') IS NULL
    ALTER TABLE dbo.applicant_references ADD occupation nvarchar(200) NULL;
IF COL_LENGTH('dbo.applicant_references', 'years_known') IS NULL
    ALTER TABLE dbo.applicant_references ADD years_known int NULL;

-- Stage 1: Add commencing_salary to applicant_employment_history and employee_employment_history
IF COL_LENGTH('dbo.applicant_employment_history', 'commencing_salary') IS NULL
    ALTER TABLE dbo.applicant_employment_history ADD commencing_salary decimal(14,2) NULL;
IF COL_LENGTH('dbo.employee_employment_history', 'commencing_salary') IS NULL
    ALTER TABLE dbo.employee_employment_history ADD commencing_salary decimal(14,2) NULL;

-- Stage 1: Add place_of_birth to applicant_personal_details and employee_personal_profiles
IF COL_LENGTH('dbo.applicant_personal_details', 'place_of_birth') IS NULL
    ALTER TABLE dbo.applicant_personal_details ADD place_of_birth nvarchar(100) NULL;
IF COL_LENGTH('dbo.employee_personal_profiles', 'place_of_birth') IS NULL
    ALTER TABLE dbo.employee_personal_profiles ADD place_of_birth nvarchar(100) NULL;

-- Stage 2: Add academic_honors to applicant_personal_details and employee_personal_profiles
IF COL_LENGTH('dbo.applicant_personal_details', 'academic_honors') IS NULL
    ALTER TABLE dbo.applicant_personal_details ADD academic_honors nvarchar(2000) NULL;
IF COL_LENGTH('dbo.employee_personal_profiles', 'academic_honors') IS NULL
    ALTER TABLE dbo.employee_personal_profiles ADD academic_honors nvarchar(2000) NULL;

-- Stage 2: Add honors_awards to applicant_education and employee_education
IF COL_LENGTH('dbo.applicant_education', 'honors_awards') IS NULL
    ALTER TABLE dbo.applicant_education ADD honors_awards nvarchar(2000) NULL;
IF COL_LENGTH('dbo.employee_education', 'honors_awards') IS NULL
    ALTER TABLE dbo.employee_education ADD honors_awards nvarchar(2000) NULL;

-- Stage 2: Sequences
IF OBJECT_ID('dbo.seq_employee_languages', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_employee_languages AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_employee_professional_memberships', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_employee_professional_memberships AS bigint START WITH 1');
IF OBJECT_ID('dbo.seq_employee_conflicts_of_interest', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_employee_conflicts_of_interest AS bigint START WITH 1');

-- Stage 2: Table employee_languages
IF OBJECT_ID('dbo.employee_languages', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.employee_languages
    (
        id bigint NOT NULL DEFAULT (NEXT VALUE FOR dbo.seq_employee_languages) PRIMARY KEY,
        employee_id bigint NOT NULL REFERENCES dbo.employees(id),
        language nvarchar(100) NOT NULL,
        written_rating int NOT NULL CONSTRAINT DF_employee_languages_written DEFAULT (3),
        spoken_rating int NOT NULL CONSTRAINT DF_employee_languages_spoken DEFAULT (3),
        created_at datetimeoffset NOT NULL,
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        deleted_at datetimeoffset NULL,
        row_version rowversion NOT NULL,
        CONSTRAINT CK_employee_languages_written CHECK (written_rating BETWEEN 1 AND 5),
        CONSTRAINT CK_employee_languages_spoken CHECK (spoken_rating BETWEEN 1 AND 5)
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.employee_languages') AND name = N'IX_employee_languages_employee')
    CREATE INDEX IX_employee_languages_employee ON dbo.employee_languages(employee_id) WHERE deleted_at IS NULL;

-- Stage 2: Table employee_professional_memberships
IF OBJECT_ID('dbo.employee_professional_memberships', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.employee_professional_memberships
    (
        id bigint NOT NULL DEFAULT (NEXT VALUE FOR dbo.seq_employee_professional_memberships) PRIMARY KEY,
        employee_id bigint NOT NULL REFERENCES dbo.employees(id),
        institution nvarchar(300) NOT NULL,
        grade_of_membership nvarchar(200) NULL,
        date_joined nvarchar(50) NULL,
        created_at datetimeoffset NOT NULL,
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        deleted_at datetimeoffset NULL,
        row_version rowversion NOT NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.employee_professional_memberships') AND name = N'IX_employee_professional_memberships_employee')
    CREATE INDEX IX_employee_professional_memberships_employee ON dbo.employee_professional_memberships(employee_id) WHERE deleted_at IS NULL;

-- Stage 2: Table employee_conflicts_of_interest
IF OBJECT_ID('dbo.employee_conflicts_of_interest', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.employee_conflicts_of_interest
    (
        id bigint NOT NULL DEFAULT (NEXT VALUE FOR dbo.seq_employee_conflicts_of_interest) PRIMARY KEY,
        employee_id bigint NOT NULL REFERENCES dbo.employees(id),
        declaration_type nvarchar(50) NOT NULL,
        person_or_entity_name nvarchar(300) NOT NULL,
        relationship_or_position nvarchar(200) NULL,
        details nvarchar(2000) NULL,
        created_at datetimeoffset NOT NULL,
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        deleted_at datetimeoffset NULL,
        row_version rowversion NOT NULL
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.employee_conflicts_of_interest') AND name = N'IX_employee_conflicts_of_interest_employee')
    CREATE INDEX IX_employee_conflicts_of_interest_employee ON dbo.employee_conflicts_of_interest(employee_id) WHERE deleted_at IS NULL;

COMMIT;
