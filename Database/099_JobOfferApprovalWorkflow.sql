/*
    HQ HRMS - Migration 099: Configurable Job Offer Approval Workflow & Extended Job Offer Terms
    - Extends dbo.job_offers with employment terms, offer template, submission/send audit fields, and terms hash.
    - Seeds RETURNED_FOR_REVISION and DECLINED statuses into OFFER_STATUS.
    - Creates configurable company-level approval workflow tables:
        1. dbo.approval_workflow_definitions
        2. dbo.approval_workflow_steps
        3. dbo.approval_requests
        4. dbo.approval_tasks
        5. dbo.job_offer_document_versions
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

-- 1. Extend dbo.job_offers with Stage 3–5 fields
IF COL_LENGTH('dbo.job_offers', 'employment_type_id') IS NULL
    ALTER TABLE dbo.job_offers ADD employment_type_id bigint NULL REFERENCES dbo.reference_values(id);
IF COL_LENGTH('dbo.job_offers', 'salary_frequency') IS NULL
    ALTER TABLE dbo.job_offers ADD salary_frequency nvarchar(30) NOT NULL CONSTRAINT DF_job_offers_salary_frequency DEFAULT(N'MONTHLY') WITH VALUES;
IF COL_LENGTH('dbo.job_offers', 'probation_months') IS NULL
    ALTER TABLE dbo.job_offers ADD probation_months int NOT NULL CONSTRAINT DF_job_offers_probation_months DEFAULT(3) WITH VALUES;
IF COL_LENGTH('dbo.job_offers', 'contract_end_date') IS NULL
    ALTER TABLE dbo.job_offers ADD contract_end_date date NULL;
IF COL_LENGTH('dbo.job_offers', 'offer_template_code') IS NULL
    ALTER TABLE dbo.job_offers ADD offer_template_code nvarchar(60) NOT NULL CONSTRAINT DF_job_offers_template_code DEFAULT(N'STANDARD_PERMANENT') WITH VALUES;
IF COL_LENGTH('dbo.job_offers', 'special_terms') IS NULL
    ALTER TABLE dbo.job_offers ADD special_terms nvarchar(2000) NULL;
IF COL_LENGTH('dbo.job_offers', 'submitted_by') IS NULL
    ALTER TABLE dbo.job_offers ADD submitted_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.job_offers', 'submitted_at') IS NULL
    ALTER TABLE dbo.job_offers ADD submitted_at datetimeoffset NULL;
IF COL_LENGTH('dbo.job_offers', 'returned_reason') IS NULL
    ALTER TABLE dbo.job_offers ADD returned_reason nvarchar(2000) NULL;
IF COL_LENGTH('dbo.job_offers', 'sent_by') IS NULL
    ALTER TABLE dbo.job_offers ADD sent_by bigint NULL REFERENCES dbo.users(id);
IF COL_LENGTH('dbo.job_offers', 'sent_at') IS NULL
    ALTER TABLE dbo.job_offers ADD sent_at datetimeoffset NULL;
IF COL_LENGTH('dbo.job_offers', 'terms_hash') IS NULL
    ALTER TABLE dbo.job_offers ADD terms_hash nvarchar(64) NULL;

-- 2. Seed additional OFFER_STATUS reference values (RETURNED_FOR_REVISION, DECLINED)
DECLARE @offerStatusTypeId bigint = (SELECT id FROM dbo.reference_types WHERE type_code = 'OFFER_STATUS');
IF @offerStatusTypeId IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.reference_values WHERE reference_type_id = @offerStatusTypeId AND company_id IS NULL AND value_code = 'RETURNED_FOR_REVISION')
        INSERT dbo.reference_values(reference_type_id, company_id, value_code, value_name, sort_order, is_system, is_active, created_at)
        VALUES (@offerStatusTypeId, NULL, 'RETURNED_FOR_REVISION', N'Returned for Revision', 3, 1, 1, SYSDATETIMEOFFSET());

    IF NOT EXISTS (SELECT 1 FROM dbo.reference_values WHERE reference_type_id = @offerStatusTypeId AND company_id IS NULL AND value_code = 'DECLINED')
        INSERT dbo.reference_values(reference_type_id, company_id, value_code, value_name, sort_order, is_system, is_active, created_at)
        VALUES (@offerStatusTypeId, NULL, 'DECLINED', N'Declined', 8, 1, 1, SYSDATETIMEOFFSET());
END;

-- 3. Create Configurable Approval Workflow Definitions & Steps
IF OBJECT_ID('dbo.seq_approval_workflow_definitions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_approval_workflow_definitions AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.approval_workflow_definitions', 'U') IS NULL
CREATE TABLE dbo.approval_workflow_definitions (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_approval_workflow_definitions) PRIMARY KEY,
    company_id bigint NOT NULL REFERENCES dbo.companies(id),
    process_code nvarchar(60) NOT NULL,
    workflow_name nvarchar(200) NOT NULL,
    version_no int NOT NULL DEFAULT(1),
    is_active bit NOT NULL DEFAULT(1),
    effective_from date NULL,
    effective_to date NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_approval_workflow_steps', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_approval_workflow_steps AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.approval_workflow_steps', 'U') IS NULL
CREATE TABLE dbo.approval_workflow_steps (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_approval_workflow_steps) PRIMARY KEY,
    workflow_definition_id bigint NOT NULL REFERENCES dbo.approval_workflow_definitions(id),
    step_order int NOT NULL CHECK(step_order >= 1),
    step_name nvarchar(200) NOT NULL,
    approver_selection_method nvarchar(40) NOT NULL CHECK(approver_selection_method IN (N'SPECIFIC_USER', N'ROLE')),
    approver_user_id bigint NULL REFERENCES dbo.users(id),
    approver_role_code nvarchar(100) NULL,
    is_required bit NOT NULL DEFAULT(1),
    min_salary_threshold decimal(14,2) NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

-- 4. Create Approval Requests & Approval Tasks (Decision / Step Instances)
IF OBJECT_ID('dbo.seq_approval_requests', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_approval_requests AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.approval_requests', 'U') IS NULL
CREATE TABLE dbo.approval_requests (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_approval_requests) PRIMARY KEY,
    company_id bigint NOT NULL REFERENCES dbo.companies(id),
    process_code nvarchar(60) NOT NULL,
    entity_id bigint NOT NULL REFERENCES dbo.job_offers(id),
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    workflow_definition_id bigint NULL REFERENCES dbo.approval_workflow_definitions(id),
    workflow_name_snapshot nvarchar(200) NOT NULL,
    workflow_version_snapshot int NOT NULL DEFAULT(1),
    status nvarchar(40) NOT NULL,
    current_step_order int NOT NULL DEFAULT(1),
    submitted_by_user_id bigint NOT NULL REFERENCES dbo.users(id),
    submitted_at datetimeoffset NOT NULL,
    completed_at datetimeoffset NULL,
    terms_hash_snapshot nvarchar(64) NOT NULL,
    cancellation_reason nvarchar(2000) NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF OBJECT_ID('dbo.seq_approval_tasks', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_approval_tasks AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.approval_tasks', 'U') IS NULL
CREATE TABLE dbo.approval_tasks (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_approval_tasks) PRIMARY KEY,
    approval_request_id bigint NOT NULL REFERENCES dbo.approval_requests(id),
    offer_id bigint NOT NULL REFERENCES dbo.job_offers(id),
    step_order int NOT NULL CHECK(step_order >= 1),
    step_name nvarchar(200) NOT NULL,
    approver_selection_method nvarchar(40) NOT NULL,
    assigned_user_id bigint NULL REFERENCES dbo.users(id),
    assigned_role_code nvarchar(100) NULL,
    is_required bit NOT NULL DEFAULT(1),
    status nvarchar(40) NOT NULL,
    decided_by_user_id bigint NULL REFERENCES dbo.users(id),
    decided_at datetimeoffset NULL,
    decision_comment nvarchar(2000) NULL,
    reassigned_from_user_id bigint NULL REFERENCES dbo.users(id),
    reassigned_by_user_id bigint NULL REFERENCES dbo.users(id),
    reassigned_at datetimeoffset NULL,
    reassign_reason nvarchar(2000) NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

-- 5. Create Job Offer Document Versions (Immutable Sent Offer Letter Snapshots)
IF OBJECT_ID('dbo.seq_job_offer_document_versions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_job_offer_document_versions AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.job_offer_document_versions', 'U') IS NULL
CREATE TABLE dbo.job_offer_document_versions (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_job_offer_document_versions) PRIMARY KEY,
    offer_id bigint NOT NULL REFERENCES dbo.job_offers(id),
    application_id bigint NOT NULL REFERENCES dbo.job_applications(id),
    version_no int NOT NULL CHECK(version_no >= 1),
    template_code nvarchar(60) NOT NULL,
    offer_no nvarchar(100) NOT NULL,
    subject nvarchar(300) NOT NULL,
    document_html nvarchar(max) NOT NULL,
    terms_snapshot_json nvarchar(max) NOT NULL,
    approval_request_id bigint NULL REFERENCES dbo.approval_requests(id),
    generated_by_user_id bigint NULL REFERENCES dbo.users(id),
    generated_at datetimeoffset NOT NULL,
    sent_to_email nvarchar(320) NULL,
    email_outbox_id bigint NULL REFERENCES dbo.email_outbox(id),
    sent_at datetimeoffset NULL,
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.approval_workflow_steps') AND name = 'UX_approval_workflow_steps_order')
    EXEC(N'CREATE UNIQUE INDEX UX_approval_workflow_steps_order ON dbo.approval_workflow_steps(workflow_definition_id, step_order) WHERE deleted_at IS NULL;');

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.approval_tasks') AND name = 'UX_approval_tasks_step')
    EXEC(N'CREATE UNIQUE INDEX UX_approval_tasks_step ON dbo.approval_tasks(approval_request_id, step_order) WHERE deleted_at IS NULL;');

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.job_offer_document_versions') AND name = 'UX_job_offer_document_versions_no')
    EXEC(N'CREATE UNIQUE INDEX UX_job_offer_document_versions_no ON dbo.job_offer_document_versions(offer_id, version_no) WHERE deleted_at IS NULL;');

IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NOT NULL
    EXEC(N'IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = ''JOB_OFFER_APPROVAL_WORKFLOW_V1'')
        INSERT dbo.hrms_setup_versions(version_key, applied_at) VALUES (''JOB_OFFER_APPROVAL_WORKFLOW_V1'', SYSUTCDATETIME());');

COMMIT TRANSACTION;
