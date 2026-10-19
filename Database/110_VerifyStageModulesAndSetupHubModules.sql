/*
    HQ HRMS - Verify Stage Modules, Setup Hub Modules and Named Actions
*/
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS'
    THROW 55410, 'Run this verification against HRMS.', 1;

-- 1. Check Version Record
IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'RECRUITMENT_STAGE_MODULES_V1')
    THROW 55411, 'Version key RECRUITMENT_STAGE_MODULES_V1 is missing.', 1;

DECLARE @group_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT' AND module_type = 'GROUP' AND deleted_at IS NULL);
IF @group_id IS NULL
    THROW 55412, 'RECRUITMENT group module is missing.', 1;

-- 2. Verify Stage Modules
DECLARE @missing_stage varchar(100);
SELECT TOP (1) @missing_stage = code
FROM (VALUES
    ('RECRUITMENT_OVERVIEW'),
    ('RECRUITMENT_REQUISITIONS'),
    ('RECRUITMENT_VACANCIES'),
    ('RECRUITMENT_CANDIDATES'),
    ('RECRUITMENT_INTERVIEWS'),
    ('RECRUITMENT_OFFERS'),
    ('RECRUITMENT_ONBOARDING'),
    ('RECRUITMENT_SETUP')
) s(code)
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.modules m
    WHERE m.module_code = s.code
      AND m.parent_module_id = @group_id
      AND m.is_active = 1
      AND m.deleted_at IS NULL
);

IF @missing_stage IS NOT NULL
    THROW 55413, 'A recruitment stage module is missing or inactive.', 1;

DECLARE @setup_id bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_SETUP' AND deleted_at IS NULL);
IF @setup_id IS NULL
    THROW 55414, 'RECRUITMENT_SETUP module is missing.', 1;

-- 3. Verify Setup Child Modules
DECLARE @missing_setup_child varchar(100);
SELECT TOP (1) @missing_setup_child = code
FROM (VALUES
    ('RECRUITMENT_FORM_FIELDS'),
    ('REQUISITION_APPROVAL_SETUP'),
    ('OFFER_APPROVAL_SETUP'),
    ('INTERVIEW_TEMPLATES_SETUP'),
    ('ONBOARDING_STAGES_SETUP'),
    ('RECRUITMENT_REFERENCE_LISTS'),
    ('RECRUITMENT_EMAIL_DELIVERY')
) s(code)
WHERE NOT EXISTS
(
    SELECT 1 FROM dbo.modules m
    WHERE m.module_code = s.code
      AND m.parent_module_id = @setup_id
      AND m.is_active = 1
      AND m.deleted_at IS NULL
);

IF @missing_setup_child IS NOT NULL
    THROW 55415, 'A recruitment setup child module is missing or inactive.', 1;

-- 4. Verify 12 Named Actions
DECLARE @action_count int =
(
    SELECT COUNT(*)
    FROM dbo.module_actions ma
    JOIN dbo.modules m ON m.id = ma.module_id
    WHERE ma.is_active = 1 AND ma.deleted_at IS NULL
      AND ma.action_code IN
      (
          'candidates.view_sensitive_contact',
          'candidates.record_decision',
          'candidates.archive',
          'offers.prepare',
          'offers.send',
          'offers.approve',
          'offers.convert_to_employee',
          'vacancies.publish_posting',
          'vacancies.close',
          'requisitions.hr_review',
          'onboarding.complete_task',
          'setup.manage_email_delivery'
      )
);

IF @action_count <> 12
    THROW 55416, 'Expected 12 active named actions, but found a different count.', 1;

PRINT 'Verification SUCCESS: All 8 stage modules, 7 setup child modules, and 12 named actions verified.';
