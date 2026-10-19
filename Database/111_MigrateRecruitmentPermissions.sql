/*
    HQ HRMS - Permission Migration from Combined Recruitment to Stage Modules

    Copies existing permissions from recruitment-management (id 19) and recruitment-tools (id 255)
    to the new stage modules and setup hub child modules.
    Seeds role_module_action_permissions for the 12 named actions based on previous capabilities.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS'
    THROW 55420, 'Run this migration against HRMS.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @mgmt_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'recruitment-management' AND deleted_at IS NULL);
DECLARE @tools_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'recruitment-tools' AND deleted_at IS NULL);
DECLARE @emp_list_id bigint = (SELECT id FROM dbo.modules WHERE route_slug = 'employee-list' AND deleted_at IS NULL);

IF @mgmt_id IS NULL OR @tools_id IS NULL
    THROW 55421, 'Source recruitment modules could not be found.', 1;

DECLARE @m_overview bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_OVERVIEW');
DECLARE @m_requisitions bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_REQUISITIONS');
DECLARE @m_vacancies bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_VACANCIES');
DECLARE @m_candidates bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_CANDIDATES');
DECLARE @m_interviews bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_INTERVIEWS');
DECLARE @m_offers bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_OFFERS');
DECLARE @m_onboarding bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_ONBOARDING');
DECLARE @m_setup bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_SETUP');

DECLARE @m_req_approval bigint = (SELECT id FROM dbo.modules WHERE module_code = 'REQUISITION_APPROVAL_SETUP');
DECLARE @m_off_approval bigint = (SELECT id FROM dbo.modules WHERE module_code = 'OFFER_APPROVAL_SETUP');
DECLARE @m_int_templates bigint = (SELECT id FROM dbo.modules WHERE module_code = 'INTERVIEW_TEMPLATES_SETUP');
DECLARE @m_onb_stages bigint = (SELECT id FROM dbo.modules WHERE module_code = 'ONBOARDING_STAGES_SETUP');
DECLARE @m_ref_lists bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_REFERENCE_LISTS');
DECLARE @m_email_delivery bigint = (SELECT id FROM dbo.modules WHERE module_code = 'RECRUITMENT_EMAIL_DELIVERY');

-- Helper table of stage destinations mapped from recruitment-management
DECLARE @stage_mapping TABLE
(
    target_module_id bigint PRIMARY KEY,
    mask_create bit,
    mask_edit bit,
    mask_delete bit,
    mask_approve bit,
    mask_export bit,
    mask_sensitive bit
);

INSERT @stage_mapping VALUES
    (@m_overview, 0, 0, 0, 0, 1, 0),
    (@m_requisitions, 1, 1, 1, 1, 1, 1),
    (@m_vacancies, 1, 1, 1, 1, 1, 1),
    (@m_candidates, 1, 1, 1, 1, 1, 1),
    (@m_interviews, 1, 1, 1, 1, 1, 1),
    (@m_offers, 1, 1, 1, 1, 1, 1),
    (@m_onboarding, 1, 1, 1, 1, 1, 1),
    (@m_setup, 0, 1, 0, 0, 0, 1),
    (@m_req_approval, 1, 1, 1, 0, 0, 1),
    (@m_off_approval, 1, 1, 1, 0, 0, 1),
    (@m_onb_stages, 1, 1, 1, 0, 0, 1),
    (@m_ref_lists, 1, 1, 1, 0, 1, 1);

-- 1. Copy permissions from recruitment-management
INSERT dbo.role_module_permissions
(
    company_id, role_id, module_id,
    can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT
    src.company_id,
    src.role_id,
    dst.target_module_id,
    src.can_view,
    CASE WHEN dst.mask_create = 1 THEN src.can_create ELSE 0 END,
    CASE WHEN dst.mask_edit = 1 THEN src.can_edit ELSE 0 END,
    CASE WHEN dst.mask_delete = 1 THEN src.can_delete ELSE 0 END,
    CASE WHEN dst.mask_approve = 1 THEN src.can_approve ELSE 0 END,
    CASE WHEN dst.mask_export = 1 THEN src.can_export ELSE 0 END,
    CASE WHEN dst.mask_sensitive = 1 THEN src.can_view_sensitive ELSE 0 END
FROM dbo.role_module_permissions src
JOIN dbo.roles r ON r.id = src.role_id
CROSS JOIN @stage_mapping dst
WHERE src.module_id = @mgmt_id
  AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS
  (
      SELECT 1 FROM dbo.role_module_permissions existing
      WHERE existing.module_id = dst.target_module_id
        AND existing.role_id = src.role_id
        AND (existing.company_id = src.company_id OR (existing.company_id IS NULL AND src.company_id IS NULL))
  );

-- 2. Copy permissions from recruitment-tools to interview templates and email delivery
IF @m_int_templates IS NOT NULL
BEGIN
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id,
        can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT
        src.company_id, src.role_id, @m_int_templates,
        src.can_view, src.can_create, src.can_edit, src.can_delete, src.can_approve, 0, src.can_view_sensitive
    FROM dbo.role_module_permissions src
    JOIN dbo.roles r ON r.id = src.role_id
    WHERE src.module_id = @tools_id
      AND r.role_code <> 'SYSTEM_DEVELOPER'
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @m_int_templates
            AND existing.role_id = src.role_id
            AND (existing.company_id = src.company_id OR (existing.company_id IS NULL AND src.company_id IS NULL))
      );
END;

IF @m_email_delivery IS NOT NULL
BEGIN
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id,
        can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT
        src.company_id, src.role_id, @m_email_delivery,
        src.can_view, 0, 0, 0, 0, src.can_export, src.can_view_sensitive
    FROM dbo.role_module_permissions src
    JOIN dbo.roles r ON r.id = src.role_id
    WHERE src.module_id = @tools_id
      AND r.role_code <> 'SYSTEM_DEVELOPER'
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @m_email_delivery
            AND existing.role_id = src.role_id
            AND (existing.company_id = src.company_id OR (existing.company_id IS NULL AND src.company_id IS NULL))
      );
END;

-- 3. Grant Named Actions in dbo.role_module_action_permissions
-- Helper to insert an action permission if not already present
-- (A) candidates.view_sensitive_contact: requires can_view_sensitive on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'candidates.view_sensitive_contact'
WHERE p.module_id = @mgmt_id AND p.can_view_sensitive = 1 AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (B) candidates.record_decision: requires can_edit on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'candidates.record_decision'
WHERE p.module_id = @mgmt_id AND p.can_edit = 1 AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (C) candidates.archive: requires can_delete or can_edit on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'candidates.archive'
WHERE p.module_id = @mgmt_id AND (p.can_delete = 1 OR p.can_edit = 1) AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (D) offers.prepare: requires can_create on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'offers.prepare'
WHERE p.module_id = @mgmt_id AND p.can_create = 1 AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (E) offers.send: requires can_edit or can_create on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'offers.send'
WHERE p.module_id = @mgmt_id AND (p.can_edit = 1 OR p.can_create = 1) AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (F) offers.approve: requires can_approve on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'offers.approve'
WHERE p.module_id = @mgmt_id AND p.can_approve = 1 AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (G) offers.convert_to_employee: requires can_create + can_edit + can_view_sensitive on recruitment-management
-- AND can_create + can_view_sensitive on employee-list
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'offers.convert_to_employee'
WHERE p.module_id = @mgmt_id
  AND p.can_create = 1 AND p.can_edit = 1 AND p.can_view_sensitive = 1
  AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND EXISTS (
      SELECT 1 FROM dbo.role_module_permissions emp
      WHERE emp.module_id = @emp_list_id
        AND emp.role_id = p.role_id
        AND (emp.company_id = p.company_id OR (emp.company_id IS NULL AND p.company_id IS NULL))
        AND emp.can_create = 1 AND emp.can_view_sensitive = 1
  )
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (H) vacancies.publish_posting: requires can_edit or can_create on recruitment-management or recruitment-tools
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'vacancies.publish_posting'
WHERE (p.module_id = @mgmt_id OR p.module_id = @tools_id)
  AND (p.can_edit = 1 OR p.can_create = 1)
  AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (I) vacancies.close: requires can_edit or can_delete on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'vacancies.close'
WHERE p.module_id = @mgmt_id AND (p.can_edit = 1 OR p.can_delete = 1) AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (J) requisitions.hr_review: requires can_approve or can_edit on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'requisitions.hr_review'
WHERE p.module_id = @mgmt_id AND (p.can_approve = 1 OR p.can_edit = 1) AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (K) onboarding.complete_task: requires can_edit on recruitment-management
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'onboarding.complete_task'
WHERE p.module_id = @mgmt_id AND p.can_edit = 1 AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

-- (L) setup.manage_email_delivery: requires can_edit or can_delete on recruitment-tools AND can_view_sensitive = 1
INSERT dbo.role_module_action_permissions (company_id, role_id, module_action_id, is_allowed, created_at)
SELECT DISTINCT p.company_id, p.role_id, ma.id, 1, @now
FROM dbo.role_module_permissions p
JOIN dbo.roles r ON r.id = p.role_id
JOIN dbo.module_actions ma ON ma.action_code = 'setup.manage_email_delivery'
WHERE p.module_id = @tools_id AND (p.can_edit = 1 OR p.can_delete = 1) AND p.can_view_sensitive = 1 AND r.role_code <> 'SYSTEM_DEVELOPER'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_action_permissions existing
      WHERE existing.module_action_id = ma.id AND existing.role_id = p.role_id
        AND (existing.company_id = p.company_id OR (existing.company_id IS NULL AND p.company_id IS NULL))
  );

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'MIGRATE_RECRUITMENT_PERMISSIONS_V1'
)
BEGIN
    INSERT dbo.hrms_setup_versions(version_key)
    VALUES('MIGRATE_RECRUITMENT_PERMISSIONS_V1');
END;

COMMIT TRANSACTION;

PRINT 'Permissions and named actions successfully migrated from combined recruitment modules.';
