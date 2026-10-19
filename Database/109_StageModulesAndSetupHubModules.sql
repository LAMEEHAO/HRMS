/*
    HQ HRMS - Stage Modules and Setup Hub Modules Migration

    Creates the new stage PAGE modules under the RECRUITMENT group:
    - Overview (recruitment-overview)
    - Requisitions (recruitment-requisitions)
    - Vacancies & Postings (recruitment-vacancies)
    - Candidates (recruitment-candidates)
    - Interviews (recruitment-interviews)
    - Offers (recruitment-offers)
    - Onboarding (recruitment-onboarding)
    - Recruitment Setup (recruitment-setup)

    Creates child setup modules under RECRUITMENT_SETUP:
    - Requisition Approval Setup (requisition-approval-setup)
    - Offer Approval Setup (offer-approval-setup)
    - Interview Templates Setup (interview-templates-setup)
    - Onboarding Stages Setup (onboarding-stages-setup)
    - Recruitment Reference Lists (recruitment-reference-lists)
    - Email Delivery Status (recruitment-email-delivery)
    Reparents RECRUITMENT_FORM_FIELDS under RECRUITMENT_SETUP.

    Seeds the 12 named actions in dbo.module_actions.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS'
    THROW 55400, 'Run this migration against HRMS.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @group_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT'
      AND module_type = 'GROUP'
      AND deleted_at IS NULL
);

IF @group_id IS NULL
    THROW 55401, 'The Recruitment group module was not found.', 1;

-- 1. Insert Stage Modules under RECRUITMENT group
DECLARE @stages TABLE
(
    module_code varchar(100) PRIMARY KEY,
    module_name nvarchar(200),
    route_slug varchar(150),
    sort_order int,
    supports_create bit,
    supports_edit bit,
    supports_delete bit,
    supports_approve bit,
    supports_export bit,
    is_sensitive bit,
    description nvarchar(500)
);

INSERT @stages
(
    module_code, module_name, route_slug, sort_order,
    supports_create, supports_edit, supports_delete, supports_approve,
    supports_export, is_sensitive, description
)
VALUES
(
    'RECRUITMENT_OVERVIEW', N'Overview', 'recruitment-overview', 1,
    0, 0, 0, 0, 1, 0,
    N'Recruitment pipeline overview with stage counts and pending action items.'
),
(
    'RECRUITMENT_REQUISITIONS', N'Requisitions', 'recruitment-requisitions', 2,
    1, 1, 1, 1, 1, 1,
    N'Requisitions, HR review, approval progress, and rejection.'
),
(
    'RECRUITMENT_VACANCIES', N'Vacancies & Postings', 'recruitment-vacancies', 3,
    1, 1, 1, 1, 1, 1,
    N'Vacancies, job postings, public application links, and candidate invitations.'
),
(
    'RECRUITMENT_CANDIDATES', N'Candidates', 'recruitment-candidates', 4,
    1, 1, 1, 1, 1, 1,
    N'Applicants, screening, employee fill-up forms, and hiring decisions.'
),
(
    'RECRUITMENT_INTERVIEWS', N'Interviews', 'recruitment-interviews', 5,
    1, 1, 1, 1, 1, 1,
    N'Interview scheduling, self-scheduling, and scorecards.'
),
(
    'RECRUITMENT_OFFERS', N'Job Offers', 'recruitment-offers', 6,
    1, 1, 1, 1, 1, 1,
    N'Offer preparation, approval workflow progress, send offer, candidate response, and employee conversion.'
),
(
    'RECRUITMENT_ONBOARDING', N'Onboarding', 'recruitment-onboarding', 7,
    1, 1, 1, 1, 1, 1,
    N'Onboarding cases, stages, and tasks.'
),
(
    'RECRUITMENT_SETUP', N'Recruitment Setup', 'recruitment-setup', 8,
    0, 1, 0, 0, 0, 1,
    N'Recruitment configuration hub for form fields, approval flows, interview templates, onboarding stages, reference lists, and email delivery.'
);

-- Insert any missing stage modules
INSERT dbo.modules
(
    module_code, module_name, parent_module_id, description, sort_order,
    is_active, created_at, module_type, route_slug,
    supports_create, supports_edit, supports_delete, supports_approve,
    supports_export, is_sensitive, is_system, workspace_scope, data_scope
)
SELECT
    s.module_code, s.module_name, @group_id, s.description, s.sort_order,
    1, @now, 'PAGE', s.route_slug,
    s.supports_create, s.supports_edit, s.supports_delete, s.supports_approve,
    s.supports_export, s.is_sensitive, 0, 'COMPANY', 'COMPANY'
FROM @stages s
WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = s.module_code);

-- Update existing stage modules to ensure active state and correct parent/slug
UPDATE m
SET m.module_name = s.module_name,
    m.parent_module_id = @group_id,
    m.description = s.description,
    m.sort_order = s.sort_order,
    m.is_active = 1,
    m.module_type = 'PAGE',
    m.route_slug = s.route_slug,
    m.supports_create = s.supports_create,
    m.supports_edit = s.supports_edit,
    m.supports_delete = s.supports_delete,
    m.supports_approve = s.supports_approve,
    m.supports_export = s.supports_export,
    m.is_sensitive = s.is_sensitive,
    m.workspace_scope = 'COMPANY',
    m.data_scope = 'COMPANY',
    m.deleted_at = NULL,
    m.updated_at = @now
FROM dbo.modules m
JOIN @stages s ON s.module_code = m.module_code;

DECLARE @setup_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'RECRUITMENT_SETUP'
      AND deleted_at IS NULL
);

IF @setup_id IS NULL
    THROW 55402, 'Recruitment Setup module could not be resolved.', 1;

-- 2. Reparent RECRUITMENT_FORM_FIELDS under RECRUITMENT_SETUP
UPDATE dbo.modules
SET parent_module_id = @setup_id,
    sort_order = 1,
    updated_at = @now
WHERE module_code = 'RECRUITMENT_FORM_FIELDS'
  AND (parent_module_id <> @setup_id OR sort_order <> 1);

-- 3. Insert child setup modules under RECRUITMENT_SETUP
DECLARE @setup_children TABLE
(
    module_code varchar(100) PRIMARY KEY,
    module_name nvarchar(200),
    route_slug varchar(150),
    sort_order int,
    supports_create bit,
    supports_edit bit,
    supports_delete bit,
    supports_approve bit,
    supports_export bit,
    is_sensitive bit,
    is_system bit,
    description nvarchar(500)
);

INSERT @setup_children
(
    module_code, module_name, route_slug, sort_order,
    supports_create, supports_edit, supports_delete, supports_approve,
    supports_export, is_sensitive, is_system, description
)
VALUES
(
    'REQUISITION_APPROVAL_SETUP', N'Requisition Approval Setup', 'requisition-approval-setup', 2,
    1, 1, 1, 0, 0, 1, 0,
    N'Requisition HR review rules and reviewer assignments.'
),
(
    'OFFER_APPROVAL_SETUP', N'Offer Approval Setup', 'offer-approval-setup', 3,
    1, 1, 1, 0, 0, 1, 0,
    N'Job offer approval chains and required approval thresholds.'
),
(
    'INTERVIEW_TEMPLATES_SETUP', N'Interview Templates Setup', 'interview-templates-setup', 4,
    1, 1, 1, 1, 0, 1, 0,
    N'Interview scorecard templates and criteria configurations.'
),
(
    'ONBOARDING_STAGES_SETUP', N'Onboarding Stages Setup', 'onboarding-stages-setup', 5,
    1, 1, 1, 0, 0, 1, 0,
    N'Onboarding workflow stages and task template configurations.'
),
(
    'RECRUITMENT_REFERENCE_LISTS', N'Recruitment Reference Lists', 'recruitment-reference-lists', 6,
    1, 1, 1, 0, 1, 1, 0,
    N'Candidate sources, vacancy statuses, and interview reference categories.'
),
(
    'RECRUITMENT_EMAIL_DELIVERY', N'Email Delivery Status', 'recruitment-email-delivery', 7,
    0, 0, 0, 0, 1, 1, 1,
    N'Monitor outgoing recruitment email queue and delivery states.'
);

INSERT dbo.modules
(
    module_code, module_name, parent_module_id, description, sort_order,
    is_active, created_at, module_type, route_slug,
    supports_create, supports_edit, supports_delete, supports_approve,
    supports_export, is_sensitive, is_system, workspace_scope, data_scope
)
SELECT
    sc.module_code, sc.module_name, @setup_id, sc.description, sc.sort_order,
    1, @now, 'PAGE', sc.route_slug,
    sc.supports_create, sc.supports_edit, sc.supports_delete, sc.supports_approve,
    sc.supports_export, sc.is_sensitive, sc.is_system, 'COMPANY', 'COMPANY'
FROM @setup_children sc
WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = sc.module_code);

UPDATE m
SET m.module_name = sc.module_name,
    m.parent_module_id = @setup_id,
    m.description = sc.description,
    m.sort_order = sc.sort_order,
    m.is_active = 1,
    m.module_type = 'PAGE',
    m.route_slug = sc.route_slug,
    m.supports_create = sc.supports_create,
    m.supports_edit = sc.supports_edit,
    m.supports_delete = sc.supports_delete,
    m.supports_approve = sc.supports_approve,
    m.supports_export = sc.supports_export,
    m.is_sensitive = sc.is_sensitive,
    m.is_system = sc.is_system,
    m.workspace_scope = 'COMPANY',
    m.data_scope = 'COMPANY',
    m.deleted_at = NULL,
    m.updated_at = @now
FROM dbo.modules m
JOIN @setup_children sc ON sc.module_code = m.module_code;

-- 4. Seed the 12 Named Actions in dbo.module_actions
DECLARE @actions TABLE
(
    target_module_code varchar(100),
    action_code varchar(100),
    label nvarchar(200),
    description nvarchar(500),
    sort_order int
);

INSERT @actions (target_module_code, action_code, label, description, sort_order)
VALUES
    ('RECRUITMENT_CANDIDATES', 'candidates.view_sensitive_contact', N'View Sensitive Contact', N'View candidate sensitive contact information such as personal phone and personal email.', 1),
    ('RECRUITMENT_CANDIDATES', 'candidates.record_decision', N'Record Hiring Decision', N'Record candidate pass, fail, or advancement decisions.', 2),
    ('RECRUITMENT_CANDIDATES', 'candidates.archive', N'Archive Candidate', N'Archive or restore candidate application records.', 3),
    ('RECRUITMENT_OFFERS', 'offers.prepare', N'Prepare Offer', N'Create and draft job offer packages.', 1),
    ('RECRUITMENT_OFFERS', 'offers.send', N'Send Offer', N'Send approved job offers to candidates.', 2),
    ('RECRUITMENT_OFFERS', 'offers.approve', N'Approve Offer', N'Approve or reject job offers in approval workflow.', 3),
    ('RECRUITMENT_OFFERS', 'offers.convert_to_employee', N'Convert to Employee', N'Convert accepted candidate into employee record in HRMS (also requires employee-list Create + View sensitive).', 4),
    ('RECRUITMENT_VACANCIES', 'vacancies.publish_posting', N'Publish Job Posting', N'Publish or unpublish public job postings.', 1),
    ('RECRUITMENT_VACANCIES', 'vacancies.close', N'Close Vacancy', N'Close active job vacancies.', 2),
    ('RECRUITMENT_REQUISITIONS', 'requisitions.hr_review', N'HR Review', N'Perform HR review, assign recruiters, and advance requisitions.', 1),
    ('RECRUITMENT_ONBOARDING', 'onboarding.complete_task', N'Complete Task', N'Mark onboarding workflow tasks as completed or skipped.', 1),
    ('RECRUITMENT_EMAIL_DELIVERY', 'setup.manage_email_delivery', N'Manage Email Delivery', N'Retry, cancel, or re-queue recruitment email delivery items.', 1);

INSERT dbo.module_actions
(
    module_id, action_code, label, description, sort_order, is_active, created_at
)
SELECT
    m.id,
    a.action_code,
    a.label,
    a.description,
    a.sort_order,
    1,
    @now
FROM @actions a
JOIN dbo.modules m ON m.module_code = a.target_module_code
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.module_actions existing
    WHERE existing.module_id = m.id
      AND existing.action_code = a.action_code
      AND existing.deleted_at IS NULL
);

-- Update any soft-deleted actions or descriptions
UPDATE ma
SET ma.label = a.label,
    ma.description = a.description,
    ma.sort_order = a.sort_order,
    ma.is_active = 1,
    ma.deleted_at = NULL,
    ma.updated_at = @now
FROM dbo.module_actions ma
JOIN dbo.modules m ON m.id = ma.module_id
JOIN @actions a ON a.target_module_code = m.module_code AND a.action_code = ma.action_code;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'RECRUITMENT_STAGE_MODULES_V1'
)
BEGIN
    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('RECRUITMENT_STAGE_MODULES_V1');
END;

COMMIT TRANSACTION;

PRINT 'Stage modules, setup hub modules, and 12 named actions successfully created.';
