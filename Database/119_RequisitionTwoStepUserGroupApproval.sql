/* Add Step 1 & Step 2 user group approval setup to requisition approval rules and routes */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> 'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%'
    THROW 55990, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRANSACTION;

-- 1. Add columns to requisition_hr_rules
IF OBJECT_ID('dbo.requisition_hr_rules', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.requisition_hr_rules', 'step1_role_id') IS NULL
        ALTER TABLE dbo.requisition_hr_rules ADD step1_role_id bigint NULL REFERENCES dbo.roles(id);

    IF COL_LENGTH('dbo.requisition_hr_rules', 'step2_role_id') IS NULL
        ALTER TABLE dbo.requisition_hr_rules ADD step2_role_id bigint NULL REFERENCES dbo.roles(id);

    IF COL_LENGTH('dbo.requisition_hr_rules', 'step2_reviewer_user_id') IS NULL
        ALTER TABLE dbo.requisition_hr_rules ADD step2_reviewer_user_id bigint NULL REFERENCES dbo.users(id);

    IF COL_LENGTH('dbo.requisition_hr_rules', 'step2_alternate_user_id') IS NULL
        ALTER TABLE dbo.requisition_hr_rules ADD step2_alternate_user_id bigint NULL REFERENCES dbo.users(id);

    -- Allow reviewer_user_id to be nullable so group-level approval without specific individual is supported
    ALTER TABLE dbo.requisition_hr_rules ALTER COLUMN reviewer_user_id bigint NULL;

    -- Backfill step1_role_id and step2_role_id on existing rules using dynamic SQL to avoid compilation binding issues
    EXEC('
        SET QUOTED_IDENTIFIER ON;
        SET ANSI_NULLS ON;

        UPDATE dbo.requisition_hr_rules
        SET step1_role_id = COALESCE(
            (SELECT TOP 1 ur.role_id FROM dbo.user_roles ur JOIN dbo.roles r ON r.id = ur.role_id WHERE ur.user_id = reviewer_user_id AND r.role_code = ''HR_MANAGER'' AND r.deleted_at IS NULL),
            (SELECT TOP 1 ur.role_id FROM dbo.user_roles ur JOIN dbo.roles r ON r.id = ur.role_id WHERE ur.user_id = reviewer_user_id AND r.deleted_at IS NULL),
            (SELECT TOP 1 id FROM dbo.roles WHERE role_code = ''HR_MANAGER'')
        )
        WHERE step1_role_id IS NULL;

        UPDATE dbo.requisition_hr_rules
        SET step2_role_id = (SELECT TOP 1 id FROM dbo.roles WHERE role_code = ''SUPER_ADMIN'')
        WHERE step2_role_id IS NULL;
    ');
END;

-- 2. Add columns to requisition_hr_routes
IF OBJECT_ID('dbo.requisition_hr_routes', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.requisition_hr_routes', 'step1_role_id') IS NULL
        ALTER TABLE dbo.requisition_hr_routes ADD step1_role_id bigint NULL REFERENCES dbo.roles(id);

    IF COL_LENGTH('dbo.requisition_hr_routes', 'step2_role_id') IS NULL
        ALTER TABLE dbo.requisition_hr_routes ADD step2_role_id bigint NULL REFERENCES dbo.roles(id);

    -- Backfill routes using dynamic SQL
    EXEC('
        SET QUOTED_IDENTIFIER ON;
        SET ANSI_NULLS ON;

        UPDATE r
        SET r.step1_role_id = h.step1_role_id,
            r.step2_role_id = h.step2_role_id
        FROM dbo.requisition_hr_routes r
        JOIN dbo.requisition_hr_rules h ON h.id = r.rule_id
        WHERE r.step1_role_id IS NULL;

        UPDATE dbo.requisition_hr_routes
        SET step1_role_id = (SELECT TOP 1 id FROM dbo.roles WHERE role_code = ''HR_MANAGER'')
        WHERE step1_role_id IS NULL;

        UPDATE dbo.requisition_hr_routes
        SET step2_role_id = (SELECT TOP 1 id FROM dbo.roles WHERE role_code = ''SUPER_ADMIN'')
        WHERE step2_role_id IS NULL;
    ');
END;

COMMIT TRANSACTION;
