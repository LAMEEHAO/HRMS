/* Add Interview One-Step User Group Approval Rule table and module registration */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55990, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Create table dbo.interview_approval_rules
IF OBJECT_ID('dbo.interview_approval_rules', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.interview_approval_rules (
        id BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        company_id BIGINT NOT NULL REFERENCES dbo.companies(id),
        department_id BIGINT NULL REFERENCES dbo.departments(id),
        role_id BIGINT NOT NULL REFERENCES dbo.roles(id),
        approver_user_id BIGINT NULL REFERENCES dbo.users(id),
        alternate_user_id BIGINT NULL REFERENCES dbo.users(id),
        version INT NOT NULL CONSTRAINT DF_interview_approval_rules_version DEFAULT 1,
        is_active BIT NOT NULL CONSTRAINT DF_interview_approval_rules_is_active DEFAULT 1,
        created_at DATETIMEOFFSET NOT NULL CONSTRAINT DF_interview_approval_rules_created_at DEFAULT SYSDATETIMEOFFSET(),
        created_by BIGINT NULL REFERENCES dbo.users(id),
        updated_at DATETIMEOFFSET NULL,
        updated_by BIGINT NULL REFERENCES dbo.users(id),
        row_version ROWVERSION NOT NULL,
        deleted_at DATETIMEOFFSET NULL
    );

    CREATE NONCLUSTERED INDEX IX_interview_approval_rules_company_dept ON dbo.interview_approval_rules (company_id, department_id, is_active, deleted_at);
END;

-- 2. Register module in dbo.modules under RECRUITMENT_SETUP if not exists
DECLARE @setupModuleId BIGINT = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'RECRUITMENT_SETUP');
IF @setupModuleId IS NULL
    SET @setupModuleId = (SELECT TOP 1 id FROM dbo.modules WHERE module_code = 'RECRUITMENT');

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug = 'interview-approval-setup')
BEGIN
    INSERT INTO dbo.modules (
        module_code, module_name, parent_module_id, description,
        sort_order, is_active, created_at, module_type, route_slug,
        supports_create, supports_edit, supports_delete, supports_approve,
        supports_export, is_sensitive, is_system, workspace_scope, data_scope
    )
    VALUES (
        'INTERVIEW_APPROVAL_SETUP', 'Interview Approval Setup', @setupModuleId,
        'Manage 1-step user group approvals for interview hiring decisions.',
        9, 1, SYSDATETIMEOFFSET(), 'PAGE', 'interview-approval-setup',
        1, 1, 0, 1,
        0, 1, 0, 'COMPANY', 'COMPANY'
    );
END
ELSE
BEGIN
    UPDATE dbo.modules
    SET parent_module_id = @setupModuleId,
        sort_order = 9,
        updated_at = SYSDATETIMEOFFSET()
    WHERE route_slug = 'interview-approval-setup';
END;

-- 3. Grant module permissions to Super Admin and HR Manager
DECLARE @interviewApprovalModuleId BIGINT = (SELECT TOP 1 id FROM dbo.modules WHERE route_slug = 'interview-approval-setup');
DECLARE @superAdminRoleId BIGINT = (SELECT TOP 1 id FROM dbo.roles WHERE role_code = 'SUPER_ADMIN' AND deleted_at IS NULL);
DECLARE @hrManagerRoleId BIGINT = (SELECT TOP 1 id FROM dbo.roles WHERE role_code = 'HR_MANAGER' AND deleted_at IS NULL);

IF @interviewApprovalModuleId IS NOT NULL AND @superAdminRoleId IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions WHERE role_id = @superAdminRoleId AND module_id = @interviewApprovalModuleId)
    BEGIN
        INSERT INTO dbo.role_module_permissions (role_id, module_id, can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive)
        VALUES (@superAdminRoleId, @interviewApprovalModuleId, 1, 1, 1, 0, 1, 0, 1);
    END;
END;

IF @interviewApprovalModuleId IS NOT NULL AND @hrManagerRoleId IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions WHERE role_id = @hrManagerRoleId AND module_id = @interviewApprovalModuleId)
    BEGIN
        INSERT INTO dbo.role_module_permissions (role_id, module_id, can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive)
        VALUES (@hrManagerRoleId, @interviewApprovalModuleId, 1, 1, 1, 0, 1, 0, 1);
    END;
END;

-- 4. Seed default company rule for each company (HR Manager user group, any member)
IF NOT EXISTS (SELECT 1 FROM dbo.interview_approval_rules WHERE deleted_at IS NULL)
BEGIN
    IF @hrManagerRoleId IS NOT NULL
    BEGIN
        INSERT INTO dbo.interview_approval_rules (company_id, department_id, role_id, approver_user_id, alternate_user_id, is_active)
        SELECT c.id, NULL, @hrManagerRoleId, NULL, NULL, 1
        FROM dbo.companies c
        WHERE c.deleted_at IS NULL;
    END;
END;

COMMIT TRANSACTION;
