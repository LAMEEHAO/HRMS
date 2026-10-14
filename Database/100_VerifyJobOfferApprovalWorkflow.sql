SET NOCOUNT ON;

IF COL_LENGTH('dbo.job_offers', 'employment_type_id') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'salary_frequency') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'probation_months') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'contract_end_date') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'offer_template_code') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'special_terms') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'submitted_by') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'submitted_at') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'returned_reason') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'sent_by') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'sent_at') IS NULL
    OR COL_LENGTH('dbo.job_offers', 'terms_hash') IS NULL
    THROW 55990, 'Missing extended job_offers columns for Job Offer Approval Workflow.', 1;

IF OBJECT_ID('dbo.approval_workflow_definitions', 'U') IS NULL
    OR OBJECT_ID('dbo.approval_workflow_steps', 'U') IS NULL
    OR OBJECT_ID('dbo.approval_requests', 'U') IS NULL
    OR OBJECT_ID('dbo.approval_tasks', 'U') IS NULL
    OR OBJECT_ID('dbo.job_offer_document_versions', 'U') IS NULL
    THROW 55991, 'Missing Job Offer Approval Workflow or Document Version tables.', 1;
