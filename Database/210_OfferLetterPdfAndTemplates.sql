/*
    HQ HRMS - Migration 210: Formal PDF Offer Letters, Signed Offer PDFs & Company Master Offer Templates
    - Extends dbo.job_offers with HR formal offer PDF metadata and candidate/HR signed offer PDF metadata.
    - Extends dbo.job_offer_document_versions with snapshot PDF metadata.
    - Creates dbo.company_offer_letter_templates for per-company downloadable DOCX/PDF offer templates.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;
SET ANSI_PADDING ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRANSACTION;

-- 1. Extend dbo.job_offers with Formal Offer PDF & Signed Offer PDF columns
IF COL_LENGTH('dbo.job_offers', 'offer_pdf_file_key') IS NULL
    ALTER TABLE dbo.job_offers ADD offer_pdf_file_key nvarchar(100) NULL;
IF COL_LENGTH('dbo.job_offers', 'offer_pdf_file_name') IS NULL
    ALTER TABLE dbo.job_offers ADD offer_pdf_file_name nvarchar(255) NULL;
IF COL_LENGTH('dbo.job_offers', 'offer_pdf_checksum') IS NULL
    ALTER TABLE dbo.job_offers ADD offer_pdf_checksum varchar(64) NULL;
IF COL_LENGTH('dbo.job_offers', 'offer_pdf_uploaded_at') IS NULL
    ALTER TABLE dbo.job_offers ADD offer_pdf_uploaded_at datetimeoffset NULL;
IF COL_LENGTH('dbo.job_offers', 'offer_pdf_uploaded_by') IS NULL
    ALTER TABLE dbo.job_offers ADD offer_pdf_uploaded_by bigint NULL REFERENCES dbo.users(id);

IF COL_LENGTH('dbo.job_offers', 'signed_offer_pdf_file_key') IS NULL
    ALTER TABLE dbo.job_offers ADD signed_offer_pdf_file_key nvarchar(100) NULL;
IF COL_LENGTH('dbo.job_offers', 'signed_offer_pdf_file_name') IS NULL
    ALTER TABLE dbo.job_offers ADD signed_offer_pdf_file_name nvarchar(255) NULL;
IF COL_LENGTH('dbo.job_offers', 'signed_offer_pdf_checksum') IS NULL
    ALTER TABLE dbo.job_offers ADD signed_offer_pdf_checksum varchar(64) NULL;
IF COL_LENGTH('dbo.job_offers', 'signed_offer_pdf_uploaded_at') IS NULL
    ALTER TABLE dbo.job_offers ADD signed_offer_pdf_uploaded_at datetimeoffset NULL;
IF COL_LENGTH('dbo.job_offers', 'signed_offer_pdf_uploaded_by') IS NULL
    ALTER TABLE dbo.job_offers ADD signed_offer_pdf_uploaded_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.job_offers', 'signed_offer_pdf_uploaded_by_kind') IS NULL
    ALTER TABLE dbo.job_offers ADD signed_offer_pdf_uploaded_by_kind nvarchar(20) NULL;

-- 2. Extend dbo.job_offer_document_versions with PDF snapshot columns
IF COL_LENGTH('dbo.job_offer_document_versions', 'offer_pdf_file_key') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD offer_pdf_file_key nvarchar(100) NULL;
IF COL_LENGTH('dbo.job_offer_document_versions', 'offer_pdf_file_name') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD offer_pdf_file_name nvarchar(255) NULL;
IF COL_LENGTH('dbo.job_offer_document_versions', 'offer_pdf_checksum') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD offer_pdf_checksum varchar(64) NULL;
IF COL_LENGTH('dbo.job_offer_document_versions', 'signed_offer_pdf_file_key') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD signed_offer_pdf_file_key nvarchar(100) NULL;
IF COL_LENGTH('dbo.job_offer_document_versions', 'signed_offer_pdf_file_name') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD signed_offer_pdf_file_name nvarchar(255) NULL;
IF COL_LENGTH('dbo.job_offer_document_versions', 'signed_offer_pdf_checksum') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD signed_offer_pdf_checksum varchar(64) NULL;
IF COL_LENGTH('dbo.job_offer_document_versions', 'signed_offer_pdf_uploaded_at') IS NULL
    ALTER TABLE dbo.job_offer_document_versions ADD signed_offer_pdf_uploaded_at datetimeoffset NULL;

-- 3. Create Company Master Offer Letter Templates table
IF OBJECT_ID('dbo.seq_company_offer_letter_templates', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_company_offer_letter_templates AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.company_offer_letter_templates', 'U') IS NULL
CREATE TABLE dbo.company_offer_letter_templates (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_company_offer_letter_templates) PRIMARY KEY,
    company_id bigint NOT NULL REFERENCES dbo.companies(id),
    title nvarchar(200) NOT NULL,
    employment_type_label nvarchar(100) NULL,
    description nvarchar(1000) NULL,
    version_label nvarchar(50) NOT NULL CONSTRAINT DF_company_offer_letter_templates_version DEFAULT(N'v1.0'),
    file_object_key nvarchar(100) NOT NULL,
    file_name nvarchar(255) NOT NULL,
    content_type nvarchar(100) NOT NULL,
    file_size_bytes bigint NOT NULL,
    checksum varchar(64) NOT NULL,
    is_active bit NOT NULL CONSTRAINT DF_company_offer_letter_templates_active DEFAULT(1),
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_company_offer_letter_templates_company' AND object_id = OBJECT_ID(N'dbo.company_offer_letter_templates'))
    CREATE INDEX IX_company_offer_letter_templates_company ON dbo.company_offer_letter_templates(company_id, is_active, deleted_at);

-- 4. Upgrade OFFER_LETTER_TEMPLATES module capabilities & sync company-scoped permissions
IF EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'OFFER_LETTER_TEMPLATES' AND deleted_at IS NULL)
BEGIN
    DECLARE @perm_now datetimeoffset = SYSDATETIMEOFFSET();

    UPDATE dbo.modules
    SET supports_create = 1,
        supports_edit = 1,
        supports_delete = 1,
        workspace_scope = 'COMPANY',
        data_scope = 'COMPANY',
        description = N'Manage company blank master offer letter templates (.docx or .pdf) for HR to download and prepare formal offer PDFs.',
        updated_at = @perm_now
    WHERE module_code = 'OFFER_LETTER_TEMPLATES'
      AND deleted_at IS NULL;

    DECLARE @offer_templates_id bigint =
    (
        SELECT TOP 1 id FROM dbo.modules
        WHERE module_code = 'OFFER_LETTER_TEMPLATES'
          AND deleted_at IS NULL
        ORDER BY id
    );

    DECLARE @has_setup_versions bit = CASE WHEN OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL THEN 1 ELSE 0 END;
    DECLARE @already_upgraded bit = 0;

    IF @has_setup_versions = 1
       AND EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'OFFER_LETTER_TEMPLATES_CRUD_V1')
        SET @already_upgraded = 1;

    IF @offer_templates_id IS NOT NULL AND @already_upgraded = 0
    BEGIN
        -- Company-scoped modules must not keep company_id IS NULL rows (Managed via Company Access Right Setup).
        DELETE FROM dbo.role_module_permissions
        WHERE module_id = @offer_templates_id
          AND company_id IS NULL;

        -- Upgrade existing company-scoped grants for admin/HR roles or roles that can create/edit Offer Approval Setup or Job Offers.
        UPDATE p
        SET can_create = 1,
            can_edit = 1,
            can_delete = 1
        FROM dbo.role_module_permissions p
        JOIN dbo.roles r ON r.id = p.role_id
        WHERE p.module_id = @offer_templates_id
          AND p.company_id IS NOT NULL
          AND r.deleted_at IS NULL
          AND (
              r.role_code IN ('SUPER_ADMIN', 'SYSTEM_DEVELOPER', 'HR_MANAGER')
              OR EXISTS (
                  SELECT 1
                  FROM dbo.role_module_permissions src
                  JOIN dbo.modules sm ON sm.id = src.module_id
                  WHERE sm.module_code IN ('OFFER_APPROVAL_SETUP', 'RECRUITMENT_OFFERS')
                    AND sm.deleted_at IS NULL
                    AND src.company_id = p.company_id
                    AND src.role_id = p.role_id
                    AND src.can_view = 1
                    AND (src.can_create = 1 OR src.can_edit = 1)
              )
          );

        -- Insert missing company-scoped grants matching OFFER_APPROVAL_SETUP or RECRUITMENT_OFFERS.
        INSERT dbo.role_module_permissions
        (
            company_id, role_id, module_id,
            can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
        )
        SELECT
            src.company_id,
            src.role_id,
            @offer_templates_id,
            1,
            MAX(CAST(src.can_create AS int)),
            MAX(CAST(src.can_edit AS int)),
            MAX(CASE WHEN sm.module_code = 'OFFER_APPROVAL_SETUP' THEN CAST(src.can_delete AS int) ELSE CAST(src.can_edit AS int) END),
            0, 0, 0
        FROM dbo.role_module_permissions src
        JOIN dbo.modules sm ON sm.id = src.module_id
        JOIN dbo.roles r ON r.id = src.role_id
        WHERE sm.module_code IN ('OFFER_APPROVAL_SETUP', 'RECRUITMENT_OFFERS')
          AND sm.deleted_at IS NULL
          AND r.deleted_at IS NULL
          AND src.company_id IS NOT NULL
          AND src.can_view = 1
          AND NOT EXISTS (
              SELECT 1
              FROM dbo.role_module_permissions existing
              WHERE existing.module_id = @offer_templates_id
                AND existing.role_id = src.role_id
                AND existing.company_id = src.company_id
          )
        GROUP BY src.company_id, src.role_id;

        -- Ensure SUPER_ADMIN and SYSTEM_DEVELOPER have company-scoped CRUD permissions for every active company.
        INSERT dbo.role_module_permissions
        (
            company_id, role_id, module_id,
            can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
        )
        SELECT
            c.id,
            r.id,
            @offer_templates_id,
            1, 1, 1, 1, 0, 0, 0
        FROM dbo.companies c
        CROSS JOIN dbo.roles r
        WHERE c.deleted_at IS NULL
          AND r.deleted_at IS NULL
          AND r.role_code IN ('SUPER_ADMIN', 'SYSTEM_DEVELOPER')
          AND NOT EXISTS (
              SELECT 1
              FROM dbo.role_module_permissions existing
              WHERE existing.module_id = @offer_templates_id
                AND existing.role_id = r.id
                AND existing.company_id = c.id
          );

        IF @has_setup_versions = 1
        BEGIN
            INSERT dbo.hrms_setup_versions (version_key)
            VALUES ('OFFER_LETTER_TEMPLATES_CRUD_V1');
        END;
    END;
END;

COMMIT TRANSACTION;
