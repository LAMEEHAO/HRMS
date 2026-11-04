/*
    HQ HRMS - Migration 146: LMS Audit Trail Sidebar Navigation
    - Adds LEARNING_AUDIT_TRAIL module under Learning (LMS) group (id = 9)
    - Sets sort_order = 6 so it appears right after Training Records:
        1. Course Catalogue (COURSE_CATALOGUE)
        2. My Training (MY_TRAINING)
        3. Team Training (TEAM_TRAINING)
        4. Course Management (COURSES_TRAINING)
        5. Training Records (TRAINING_RECORDS)
        6. Audit Trail (LEARNING_AUDIT_TRAIL)
    - Grants can_view, can_export, can_view_sensitive to all administrative roles that manage courses
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRANSACTION;

DECLARE @learningParentId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'LEARNING');
IF @learningParentId IS NULL
    THROW 55601, 'Parent module LEARNING not found.', 1;

DECLARE @newModuleId bigint;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEARNING_AUDIT_TRAIL')
BEGIN
    SET @newModuleId = (SELECT ISNULL(MAX(id), 0) + 1 FROM dbo.modules);

    INSERT INTO dbo.modules(
        id, module_code, module_name, parent_module_id, description,
        sort_order, is_active, created_at, module_type, route_slug,
        icon_key, supports_create, supports_edit, supports_delete, supports_approve,
        supports_export, is_sensitive, is_system, workspace_scope, data_scope
    )
    VALUES (
        @newModuleId, 'LEARNING_AUDIT_TRAIL', N'Audit Trail', @learningParentId,
        N'LMS audit trail tracking course creation, syllabus revisions, publishing lifecycle, target assignments, enrollments, assessment outcomes, and certifications.',
        6, 1, SYSDATETIMEOFFSET(), 'PAGE', 'learning-audit-trail',
        'history', 0, 0, 0, 0, 1, 1, 0, 'COMPANY', 'COMPANY'
    );
END
ELSE
BEGIN
    SELECT @newModuleId = id FROM dbo.modules WHERE module_code = 'LEARNING_AUDIT_TRAIL';
    UPDATE dbo.modules
    SET is_active = 1,
        sort_order = 6,
        module_name = N'Audit Trail',
        route_slug = 'learning-audit-trail',
        parent_module_id = @learningParentId
    WHERE id = @newModuleId;
END

-- Grant view and export rights for roles that have access to Course Management (module_id = 28)
INSERT INTO dbo.role_module_permissions(
    role_id, module_id, company_id, can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
)
SELECT DISTINCT
    p.role_id,
    @newModuleId,
    p.company_id,
    1, 0, 0, 0, 0, 1, 1
FROM dbo.role_module_permissions p
WHERE p.module_id = 28 AND p.can_view = 1
  AND NOT EXISTS (
      SELECT 1 FROM dbo.role_module_permissions x
      WHERE x.role_id = p.role_id
        AND x.module_id = @newModuleId
        AND ISNULL(x.company_id, -1) = ISNULL(p.company_id, -1)
  );

COMMIT TRANSACTION;
