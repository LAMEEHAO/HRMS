/*
    HQ HRMS - Migration 116: Company Career Settings and Vacancy Public Fields
    - Creates sequence dbo.seq_company_career_settings
    - Creates table dbo.company_career_settings
    - Adds public_slug, public_summary, public_benefits, show_salary_on_career_page to dbo.job_vacancies
    - Creates filtered unique index for vacancy public_slug per company
    - Seeds default career settings for existing companies
    - Backfills public_slug for existing vacancies
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55400, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

-- 1. Sequence for company_career_settings
IF OBJECT_ID('dbo.seq_company_career_settings', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_company_career_settings AS bigint START WITH 1 INCREMENT BY 1');

-- 2. Table dbo.company_career_settings
IF OBJECT_ID('dbo.company_career_settings', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.company_career_settings (
        id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_company_career_settings) PRIMARY KEY,
        company_id bigint NOT NULL REFERENCES dbo.companies(id),
        public_slug varchar(100) NOT NULL,
        is_enabled bit NOT NULL DEFAULT(1),
        intro_headline nvarchar(200) NULL,
        intro_text nvarchar(2000) NULL,
        accent_colour varchar(10) NOT NULL DEFAULT('#0f766e'),
        contact_email nvarchar(320) NULL,
        privacy_notice_url nvarchar(500) NULL,
        created_at datetimeoffset NOT NULL DEFAULT(SYSDATETIMEOFFSET()),
        created_by bigint NULL REFERENCES dbo.users(id),
        updated_at datetimeoffset NULL,
        updated_by bigint NULL REFERENCES dbo.users(id),
        deleted_at datetimeoffset NULL,
        row_version rowversion NOT NULL
    );

    CREATE UNIQUE NONCLUSTERED INDEX UQ_company_career_settings_company
        ON dbo.company_career_settings(company_id)
        WHERE deleted_at IS NULL;

    CREATE UNIQUE NONCLUSTERED INDEX UQ_company_career_settings_slug
        ON dbo.company_career_settings(public_slug)
        WHERE deleted_at IS NULL;
END;

-- 3. Add career columns to dbo.job_vacancies
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'public_slug')
BEGIN
    ALTER TABLE dbo.job_vacancies ADD public_slug varchar(200) NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'public_summary')
BEGIN
    ALTER TABLE dbo.job_vacancies ADD public_summary nvarchar(1000) NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'public_benefits')
BEGIN
    ALTER TABLE dbo.job_vacancies ADD public_benefits nvarchar(2000) NULL;
END;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'show_salary_on_career_page')
BEGIN
    ALTER TABLE dbo.job_vacancies ADD show_salary_on_career_page bit NOT NULL CONSTRAINT DF_job_vacancies_show_salary DEFAULT (0);
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'UQ_job_vacancies_company_public_slug')
BEGIN
    EXEC('CREATE UNIQUE NONCLUSTERED INDEX UQ_job_vacancies_company_public_slug
        ON dbo.job_vacancies(company_id, public_slug)
        WHERE deleted_at IS NULL AND public_slug IS NOT NULL;');
END;

-- 4. Seed default company_career_settings for existing companies
INSERT dbo.company_career_settings (company_id, public_slug, is_enabled, intro_headline, intro_text, accent_colour, contact_email, created_at)
SELECT
    c.id,
    LOWER(REPLACE(REPLACE(LTRIM(RTRIM(COALESCE(NULLIF(c.company_code, ''), 'company-' + CAST(c.id AS varchar(20))))), ' ', '-'), '_', '-')),
    1,
    N'Careers at ' + c.company_name,
    N'Explore exciting career opportunities and grow with our team at ' + c.company_name + N'.',
    '#0f766e',
    c.email,
    @now
FROM dbo.companies c
WHERE c.deleted_at IS NULL
  AND NOT EXISTS (
      SELECT 1 FROM dbo.company_career_settings s
      WHERE s.company_id = c.id AND s.deleted_at IS NULL
  );

-- 5. Backfill public_slug for existing vacancies where NULL
EXEC('UPDATE v
SET v.public_slug = LOWER(
    REPLACE(
        REPLACE(
            REPLACE(
                LTRIM(RTRIM(COALESCE(NULLIF(v.title, ''''), ''job''))) + ''-'' + LTRIM(RTRIM(COALESCE(NULLIF(v.vacancy_code, ''''), CAST(v.id AS varchar(20))))),
                '' '', ''-''
            ),
            ''/'', ''-''
        ),
        ''--'', ''-''
    )
)
FROM dbo.job_vacancies v
WHERE v.public_slug IS NULL;');

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'COMPANY_CAREER_SETTINGS_V1')
BEGIN
    INSERT dbo.hrms_setup_versions(version_key) VALUES('COMPANY_CAREER_SETTINGS_V1');
END;

COMMIT TRANSACTION;

PRINT 'Company career settings and vacancy public fields migration completed successfully.';
