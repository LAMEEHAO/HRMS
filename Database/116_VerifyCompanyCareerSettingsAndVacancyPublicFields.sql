/*
    HQ HRMS - Verify Migration 116: Company Career Settings and Vacancy Public Fields
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS'
    THROW 55400, 'Run this verification against HRMS.', 1;

IF OBJECT_ID('dbo.company_career_settings', 'U') IS NULL
    THROW 55401, 'Table dbo.company_career_settings is missing.', 1;

IF OBJECT_ID('dbo.seq_company_career_settings', 'SO') IS NULL
    THROW 55402, 'Sequence dbo.seq_company_career_settings is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'public_slug')
    THROW 55403, 'Column public_slug on dbo.job_vacancies is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'public_summary')
    THROW 55404, 'Column public_summary on dbo.job_vacancies is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'public_benefits')
    THROW 55405, 'Column public_benefits on dbo.job_vacancies is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'show_salary_on_career_page')
    THROW 55406, 'Column show_salary_on_career_page on dbo.job_vacancies is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.job_vacancies') AND name = 'UQ_job_vacancies_company_public_slug')
    THROW 55407, 'Index UQ_job_vacancies_company_public_slug is missing.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'COMPANY_CAREER_SETTINGS_V1')
    THROW 55408, 'Setup version COMPANY_CAREER_SETTINGS_V1 is missing.', 1;

PRINT 'PASS: Company career settings and vacancy public fields verification succeeded.';
