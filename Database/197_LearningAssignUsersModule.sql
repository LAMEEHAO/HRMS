/*
    HRMS - Migration 197: Register Dedicated LMS "Assign Users" Module & Access Rights
    - Adds LEARNING_ASSIGN_USERS page module under Learning (LMS) group (route 'learning-assign-users')
    - Sets supports_create = 1, supports_edit = 1, supports_delete = 1 so Access Right Setup exposes
      View / Create (Assign Staff & Sync) / Edit (Visibility Rules & Move Version) / Delete (Unassign)
      for assignment to any user group.
    - Orders active Learning (LMS) sidebar pages:
        4. Course Management (COURSES_TRAINING)
        5. Assign Users (LEARNING_ASSIGN_USERS)
        6. Training Records (TRAINING_RECORDS)
        7. Audit Trail (LEARNING_AUDIT_TRAIL)
        8. Shared Course Library (SHARED_COURSE_LIBRARY)
    - Seeds initial permissions mirroring COURSES_TRAINING (only where absent) and ensures
      HR_MANAGER, SUPER_ADMIN, and SYSTEM_DEVELOPER have default rights across active companies.
    Safe to run repeatedly.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_WARNINGS ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55510, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();

DECLARE @learningParentId bigint =
(
    SELECT TOP 1 id FROM dbo.modules
    WHERE module_code = 'LEARNING'
      AND deleted_at IS NULL
    ORDER BY id
);

IF @learningParentId IS NULL
    THROW 55511, 'Parent module LEARNING not found.', 1;

-- 1. Insert or update LEARNING_ASSIGN_USERS under Learning (LMS)
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'LEARNING_ASSIGN_USERS')
BEGIN
    INSERT dbo.modules
    (
        module_code, module_name, parent_module_id, description, sort_order,
        is_active, created_at, module_type, route_slug, icon_key,
        supports_create, supports_edit, supports_delete, supports_approve,
        supports_export, is_sensitive, is_system, workspace_scope, data_scope
    )
    VALUES
    (
        'LEARNING_ASSIGN_USERS', N'Assign Users', @learningParentId,
        N'Assign employees to published courses, manage course catalogue visibility and auto-enrolment rules, unassign incomplete enrollments, and migrate in-progress learners to newer versions.',
        5, 1, @now, 'PAGE', 'learning-assign-users', 'people',
        1, 1, 1, 0,
        0, 0, 0, 'COMPANY', 'COMPANY'
    );
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET module_name = N'Assign Users',
        parent_module_id = @learningParentId,
        description = N'Assign employees to published courses, manage course catalogue visibility and auto-enrolment rules, unassign incomplete enrollments, and migrate in-progress learners to newer versions.',
        sort_order = 5,
        is_active = 1,
        module_type = 'PAGE',
        route_slug = 'learning-assign-users',
        icon_key = 'people',
        supports_create = 1,
        supports_edit = 1,
        supports_delete = 1,
        supports_approve = 0,
        supports_export = 0,
        is_sensitive = 0,
        is_system = 0,
        workspace_scope = 'COMPANY',
        data_scope = 'COMPANY',
        deleted_at = NULL,
        updated_at = @now
    WHERE module_code = 'LEARNING_ASSIGN_USERS';
END;

-- 2. Keep sibling active Learning (LMS) modules in consistent sidebar order
UPDATE dbo.modules SET sort_order = 4 WHERE module_code = 'COURSES_TRAINING' AND deleted_at IS NULL;
UPDATE dbo.modules SET sort_order = 6 WHERE module_code = 'TRAINING_RECORDS' AND deleted_at IS NULL;
UPDATE dbo.modules SET sort_order = 7 WHERE module_code = 'LEARNING_AUDIT_TRAIL' AND deleted_at IS NULL;
UPDATE dbo.modules SET sort_order = 8 WHERE module_code = 'SHARED_COURSE_LIBRARY' AND deleted_at IS NULL;

DECLARE @assignUsersModId bigint = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'LEARNING_ASSIGN_USERS' AND deleted_at IS NULL);
DECLARE @coursesTrainingModId bigint = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'COURSES_TRAINING' AND deleted_at IS NULL);

-- 3a. Copy baseline rights from COURSES_TRAINING where missing
IF @assignUsersModId IS NOT NULL AND @coursesTrainingModId IS NOT NULL
    AND ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'PersonalLearningSchemaOnly')), 0) = 0
BEGIN
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id,
        can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT DISTINCT
        p.company_id,
        p.role_id,
        @assignUsersModId,
        1,
        p.can_create,
        p.can_edit,
        p.can_delete,
        0, 0, 0
    FROM dbo.role_module_permissions p
    JOIN dbo.roles r ON r.id = p.role_id
    WHERE p.module_id = @coursesTrainingModId
      AND p.can_view = 1
      AND r.deleted_at IS NULL
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @assignUsersModId
            AND existing.role_id = p.role_id
            AND ((existing.company_id IS NULL AND p.company_id IS NULL) OR existing.company_id = p.company_id)
      );
END;

-- 3b. Ensure HR_MANAGER, SUPER_ADMIN, and SYSTEM_DEVELOPER have default rights per active company
IF @assignUsersModId IS NOT NULL
    AND ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'PersonalLearningSchemaOnly')), 0) = 0
BEGIN
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id,
        can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT
        c.id,
        r.id,
        @assignUsersModId,
        1, 1, 1, 1, 0, 0, 0
    FROM dbo.companies c
    CROSS JOIN dbo.roles r
    WHERE c.deleted_at IS NULL
      AND r.deleted_at IS NULL
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN', 'SYSTEM_DEVELOPER')
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @assignUsersModId
            AND existing.role_id = r.id
            AND existing.company_id = c.id
      );

    -- Company-agnostic (NULL company_id) defaults for admin roles if absent
    INSERT dbo.role_module_permissions
    (
        company_id, role_id, module_id,
        can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
    )
    SELECT
        NULL,
        r.id,
        @assignUsersModId,
        1, 1, 1, 1, 0, 0, 0
    FROM dbo.roles r
    WHERE r.deleted_at IS NULL
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN', 'SYSTEM_DEVELOPER')
      AND NOT EXISTS
      (
          SELECT 1 FROM dbo.role_module_permissions existing
          WHERE existing.module_id = @assignUsersModId
            AND existing.role_id = r.id
            AND existing.company_id IS NULL
      );
END;

-- 4. Record Migration Version
IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'LEARNING_ASSIGN_USERS_MODULE_V1')
    BEGIN
        INSERT dbo.hrms_setup_versions (version_key)
        VALUES ('LEARNING_ASSIGN_USERS_MODULE_V1');
    END;
END;

COMMIT TRANSACTION;
PRINT 'Migration 197 (LEARNING_ASSIGN_USERS) completed successfully.';
