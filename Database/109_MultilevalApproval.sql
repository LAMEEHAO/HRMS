-- =====================================================================
-- 109_MultiLevelApproval.sql
-- Multi-level approval:
--   * ApprovalFlows / ApprovalFlowLevels        - the set-up (Approval Setup page): which requests
--     (process, optional category such as a claim type, optional value range such as an amount)
--     need approval from several people, and who approves at each level, in order.
--   * ApprovalFlowRequests / ApprovalFlowRequestSteps - one row per submitted item that follows a
--     flow, with a snapshot of its levels and each level's decision.
--   * Navigation: e-Leave/Payroll area -> "Approval Setup" (HR Manager, Super Admin) and
--     "My Approvals" (everyone who may be an approver). Both are normal module rows, so the Access
--     Right Setup page can change who sees them.
-- Idempotent: safe to run more than once. Never deletes data. The recruitment tables
-- approval_workflow_* / approval_requests / approval_tasks are separate and untouched.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.ApprovalFlows', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApprovalFlows
    (
        Id          BIGINT         IDENTITY(1,1) NOT NULL PRIMARY KEY,
        CompanyId   BIGINT         NOT NULL,
        ProcessCode NVARCHAR(30)   NOT NULL,
        Name        NVARCHAR(100)  NOT NULL,
        Category    NVARCHAR(50)   NULL,
        MinValue    DECIMAL(18,2)  NULL,   -- applies from this value (inclusive)
        MaxValue    DECIMAL(18,2)  NULL,   -- applies up to this value (exclusive)
        IsActive    BIT            NOT NULL CONSTRAINT DF_ApprovalFlows_IsActive DEFAULT (1),
        CreatedAt   DATETIME2      NOT NULL CONSTRAINT DF_ApprovalFlows_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt   DATETIME2      NULL,
        CreatedBy   BIGINT         NULL,
        UpdatedBy   BIGINT         NULL,
        CONSTRAINT CK_ApprovalFlows_Range CHECK (MinValue IS NULL OR MaxValue IS NULL OR MaxValue > MinValue)
    );
    CREATE UNIQUE INDEX UX_ApprovalFlows_Company_Process_Name ON dbo.ApprovalFlows (CompanyId, ProcessCode, Name);
END;
GO

IF OBJECT_ID(N'dbo.ApprovalFlowLevels', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApprovalFlowLevels
    (
        Id                 BIGINT        IDENTITY(1,1) NOT NULL PRIMARY KEY,
        FlowId             BIGINT        NOT NULL,
        LevelOrder         INT           NOT NULL,
        LevelName          NVARCHAR(100) NOT NULL,
        ApproverType       NVARCHAR(20)  NOT NULL,
        RoleCode           NVARCHAR(50)  NULL,
        ApproverEmployeeId BIGINT        NULL,
        CONSTRAINT FK_ApprovalFlowLevels_Flow FOREIGN KEY (FlowId) REFERENCES dbo.ApprovalFlows (Id) ON DELETE CASCADE,
        CONSTRAINT CK_ApprovalFlowLevels_Type CHECK (ApproverType IN (N'ROLE', N'DEPARTMENT_HEAD', N'SUPERVISOR', N'EMPLOYEE'))
    );
    CREATE UNIQUE INDEX UX_ApprovalFlowLevels_Flow_Order ON dbo.ApprovalFlowLevels (FlowId, LevelOrder);
END;
GO

IF OBJECT_ID(N'dbo.ApprovalFlowRequests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApprovalFlowRequests
    (
        Id                  BIGINT        IDENTITY(1,1) NOT NULL PRIMARY KEY,
        CompanyId           BIGINT        NOT NULL,
        FlowId              BIGINT        NULL,            -- no FK on purpose: history survives a flow being changed
        FlowName            NVARCHAR(100) NOT NULL,
        ProcessCode         NVARCHAR(30)  NOT NULL,
        EntityId            BIGINT        NOT NULL,        -- e.g. ClaimApplications.Id
        ApplicantUserId     BIGINT        NOT NULL,
        ApplicantEmployeeId BIGINT        NOT NULL,
        Summary             NVARCHAR(300) NOT NULL,
        RequestValue        DECIMAL(18,2) NOT NULL,
        Status              NVARCHAR(20)  NOT NULL,        -- Pending | Approved | Rejected | Cancelled
        CurrentLevel        INT           NOT NULL,
        TotalLevels         INT           NOT NULL,
        SubmittedAt         DATETIME2     NOT NULL,
        CompletedAt         DATETIME2     NULL,
        RowVersion          ROWVERSION    NOT NULL,
        CONSTRAINT CK_ApprovalFlowRequests_Status CHECK (Status IN (N'Pending', N'Approved', N'Rejected', N'Cancelled'))
    );
    -- One approval chain per item.
    CREATE UNIQUE INDEX UX_ApprovalFlowRequests_Company_Process_Entity ON dbo.ApprovalFlowRequests (CompanyId, ProcessCode, EntityId);
    CREATE INDEX IX_ApprovalFlowRequests_Company_Status ON dbo.ApprovalFlowRequests (CompanyId, Status);
END;
GO

IF OBJECT_ID(N'dbo.ApprovalFlowRequestSteps', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApprovalFlowRequestSteps
    (
        Id               BIGINT         IDENTITY(1,1) NOT NULL PRIMARY KEY,
        RequestId        BIGINT         NOT NULL,
        LevelOrder       INT            NOT NULL,
        LevelName        NVARCHAR(100)  NOT NULL,
        ApproverType     NVARCHAR(20)   NOT NULL,
        RoleCode         NVARCHAR(50)   NULL,
        AssignedUserId   BIGINT         NULL,
        AssignedLabel    NVARCHAR(200)  NOT NULL,
        IsFallback       BIT            NOT NULL CONSTRAINT DF_ApprovalFlowRequestSteps_IsFallback DEFAULT (0),
        Status           NVARCHAR(20)   NOT NULL,          -- Waiting | Pending | Approved | Rejected | Skipped
        DecidedByUserId  BIGINT         NULL,
        DecidedByName    NVARCHAR(200)  NULL,
        DecidedAt        DATETIME2      NULL,
        Comment          NVARCHAR(1000) NULL,
        CONSTRAINT FK_ApprovalFlowRequestSteps_Request FOREIGN KEY (RequestId) REFERENCES dbo.ApprovalFlowRequests (Id) ON DELETE CASCADE,
        CONSTRAINT CK_ApprovalFlowRequestSteps_Status CHECK (Status IN (N'Waiting', N'Pending', N'Approved', N'Rejected', N'Skipped'))
    );
    CREATE UNIQUE INDEX UX_ApprovalFlowRequestSteps_Request_Order ON dbo.ApprovalFlowRequestSteps (RequestId, LevelOrder);
    CREATE INDEX IX_ApprovalFlowRequestSteps_Assigned_Status ON dbo.ApprovalFlowRequestSteps (AssignedUserId, Status);
END;
GO

-- ---------------------------------------------------------------------
-- Navigation (same pattern as 103_DepartmentShiftsAndLeaveProration.sql)
-- ---------------------------------------------------------------------
IF OBJECT_ID(N'dbo.modules', N'U') IS NOT NULL
BEGIN
    DECLARE @parent bigint = COALESCE(
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'PAYROLL' AND deleted_at IS NULL),
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'LEAVE' AND deleted_at IS NULL),
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'DASHBOARD' AND deleted_at IS NULL));

    IF @parent IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'APPROVAL_SETUP')
            INSERT dbo.modules(module_code, module_name, parent_module_id, sort_order, is_active, created_at,
                               module_type, route_slug, supports_create, supports_edit, supports_delete,
                               supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope)
            SELECT 'APPROVAL_SETUP', N'Approval Setup', @parent, COALESCE(MAX(sort_order), 0) + 1, 1,
                   SYSDATETIMEOFFSET(), 'PAGE', 'approval-setup', 1, 1, 1, 0, 0, 0, 1, 'COMPANY', 'COMPANY'
            FROM dbo.modules WHERE parent_module_id = @parent;

        IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'MY_APPROVALS')
            INSERT dbo.modules(module_code, module_name, parent_module_id, sort_order, is_active, created_at,
                               module_type, route_slug, supports_create, supports_edit, supports_delete,
                               supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope)
            SELECT 'MY_APPROVALS', N'My Approvals', @parent, COALESCE(MAX(sort_order), 0) + 1, 1,
                   SYSDATETIMEOFFSET(), 'PAGE', 'my-approvals', 0, 0, 0, 1, 0, 0, 1, 'COMPANY', 'COMPANY'
            FROM dbo.modules WHERE parent_module_id = @parent;
    END;

    DECLARE @setupModule bigint = (SELECT id FROM dbo.modules WHERE module_code = 'APPROVAL_SETUP' AND deleted_at IS NULL);
    DECLARE @inboxModule bigint = (SELECT id FROM dbo.modules WHERE module_code = 'MY_APPROVALS' AND deleted_at IS NULL);

    IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NOT NULL
    BEGIN
        DECLARE @scopes TABLE (company_id bigint NULL);
        INSERT @scopes VALUES (NULL);
        INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;

        -- Approval Setup: HR Manager / Super Admin (same audience as Leave Setup).
        IF @setupModule IS NOT NULL
            INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                               can_delete, can_approve, can_export, can_view_sensitive)
            SELECT s.company_id, r.id, @setupModule, 1, 1, 1, 1, 0, 0, 0
            FROM @scopes s CROSS JOIN dbo.roles r
            WHERE r.deleted_at IS NULL
              AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
              AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions p
                              WHERE p.role_id = r.id AND p.module_id = @setupModule
                                AND (p.company_id = s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));

        -- My Approvals: anyone who can be named as an approver (department heads and supervisors
        -- usually hold the Manager / Supervisor or Employee group). Which requests appear is decided by
        -- the approval engine, not by this grant.
        IF @inboxModule IS NOT NULL
            INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                               can_delete, can_approve, can_export, can_view_sensitive)
            SELECT s.company_id, r.id, @inboxModule, 1, 0, 0, 0, 1, 0, 0
            FROM @scopes s CROSS JOIN dbo.roles r
            WHERE r.deleted_at IS NULL
              AND r.role_code IN ('EMPLOYEE', 'MANAGER_SUPERVISOR', 'HR_MANAGER', 'SUPER_ADMIN')
              AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions p
                              WHERE p.role_id = r.id AND p.module_id = @inboxModule
                                AND (p.company_id = s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));
    END;
END;
GO
