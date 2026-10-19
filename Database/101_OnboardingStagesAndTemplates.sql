/*
    HQ HRMS - Migration 101: Configurable Onboarding Stages & Task Templates (Phase 1)
    - Creates dbo.seq_onboarding_stage_definitions and dbo.seq_onboarding_task_templates.
    - Creates table dbo.onboarding_stage_definitions.
    - Creates table dbo.onboarding_task_templates.
    - Extends dbo.onboarding_cases with current_stage_id.
    - Extends dbo.onboarding_tasks with stage_definition_id, category, and sequence.
    - Seeds system default onboarding stages:
        1. PRE_BOARDING (Pre-Boarding & IT Setup)
        2. DAY_ONE (First Day Compliance & Records)
        3. ORIENTATION (Induction & Orientation)
        4. COMPLETED (Completed - Final Stage)
    - Seeds default task templates for the stages (7 standard pre-boarding/onboarding tasks).
    - Backfills existing onboarding cases and tasks.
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

-- 1. Create Sequences
IF OBJECT_ID('dbo.seq_onboarding_stage_definitions', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_onboarding_stage_definitions AS bigint START WITH 1 INCREMENT BY 1');

IF OBJECT_ID('dbo.seq_onboarding_task_templates', 'SO') IS NULL
    EXEC('CREATE SEQUENCE dbo.seq_onboarding_task_templates AS bigint START WITH 1 INCREMENT BY 1');

-- 2. Create dbo.onboarding_stage_definitions
IF OBJECT_ID('dbo.onboarding_stage_definitions', 'U') IS NULL
CREATE TABLE dbo.onboarding_stage_definitions (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_onboarding_stage_definitions) PRIMARY KEY,
    company_id bigint NULL REFERENCES dbo.companies(id),
    stage_code nvarchar(60) NOT NULL,
    stage_name nvarchar(200) NOT NULL,
    description nvarchar(500) NULL,
    sequence int NOT NULL DEFAULT(1),
    is_final_stage bit NOT NULL DEFAULT(0),
    is_active bit NOT NULL DEFAULT(1),
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

-- 3. Create dbo.onboarding_task_templates
IF OBJECT_ID('dbo.onboarding_task_templates', 'U') IS NULL
CREATE TABLE dbo.onboarding_task_templates (
    id bigint NOT NULL DEFAULT(NEXT VALUE FOR dbo.seq_onboarding_task_templates) PRIMARY KEY,
    company_id bigint NULL REFERENCES dbo.companies(id),
    stage_definition_id bigint NOT NULL REFERENCES dbo.onboarding_stage_definitions(id),
    task_code nvarchar(60) NOT NULL,
    task_name nvarchar(200) NOT NULL,
    description nvarchar(1000) NULL,
    category nvarchar(60) NOT NULL DEFAULT(N'General'),
    owner_role nvarchar(60) NOT NULL DEFAULT(N'HR'),
    is_required bit NOT NULL DEFAULT(1),
    relative_due_days int NOT NULL DEFAULT(0),
    sequence int NOT NULL DEFAULT(1),
    is_active bit NOT NULL DEFAULT(1),
    created_at datetimeoffset NOT NULL,
    created_by bigint NULL REFERENCES dbo.users(id),
    updated_at datetimeoffset NULL,
    updated_by bigint NULL REFERENCES dbo.users(id),
    deleted_at datetimeoffset NULL,
    row_version rowversion NOT NULL
);

-- 4. Extend dbo.onboarding_cases with current_stage_id
IF COL_LENGTH('dbo.onboarding_cases', 'current_stage_id') IS NULL
    ALTER TABLE dbo.onboarding_cases ADD current_stage_id bigint NULL REFERENCES dbo.onboarding_stage_definitions(id);

-- 5. Extend dbo.onboarding_tasks with stage_definition_id, category, and sequence
IF COL_LENGTH('dbo.onboarding_tasks', 'stage_definition_id') IS NULL
    ALTER TABLE dbo.onboarding_tasks ADD stage_definition_id bigint NULL REFERENCES dbo.onboarding_stage_definitions(id);

IF COL_LENGTH('dbo.onboarding_tasks', 'category') IS NULL
    ALTER TABLE dbo.onboarding_tasks ADD category nvarchar(60) NULL;

IF COL_LENGTH('dbo.onboarding_tasks', 'sequence') IS NULL
    ALTER TABLE dbo.onboarding_tasks ADD sequence int NOT NULL CONSTRAINT DF_onboarding_tasks_sequence DEFAULT(1) WITH VALUES;

-- 6. Seed System Default Stages (Global, company_id IS NULL)
DECLARE @stagePreBoarding bigint;
DECLARE @stageDayOne bigint;
DECLARE @stageOrientation bigint;
DECLARE @stageCompleted bigint;

SELECT @stagePreBoarding = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'PRE_BOARDING' AND deleted_at IS NULL;
IF @stagePreBoarding IS NULL
BEGIN
    INSERT INTO dbo.onboarding_stage_definitions (company_id, stage_code, stage_name, description, sequence, is_final_stage, is_active, created_at)
    VALUES (NULL, 'PRE_BOARDING', N'Pre-Boarding & IT Setup', N'System accounts, equipment requisition, and employment contract signing.', 1, 0, 1, SYSDATETIMEOFFSET());
    SELECT @stagePreBoarding = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'PRE_BOARDING' AND deleted_at IS NULL;
END

SELECT @stageDayOne = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'DAY_ONE' AND deleted_at IS NULL;
IF @stageDayOne IS NULL
BEGIN
    INSERT INTO dbo.onboarding_stage_definitions (company_id, stage_code, stage_name, description, sequence, is_final_stage, is_active, created_at)
    VALUES (NULL, 'DAY_ONE', N'First Day Compliance & Records', N'Bank account submission, emergency contact verification, and dependants review.', 2, 0, 1, SYSDATETIMEOFFSET());
    SELECT @stageDayOne = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'DAY_ONE' AND deleted_at IS NULL;
END

SELECT @stageOrientation = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'ORIENTATION' AND deleted_at IS NULL;
IF @stageOrientation IS NULL
BEGIN
    INSERT INTO dbo.onboarding_stage_definitions (company_id, stage_code, stage_name, description, sequence, is_final_stage, is_active, created_at)
    VALUES (NULL, 'ORIENTATION', N'Orientation & Onboarding Tasks', N'Company orientation, departmental induction, and remaining onboarding checklist tasks.', 3, 0, 1, SYSDATETIMEOFFSET());
    SELECT @stageOrientation = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'ORIENTATION' AND deleted_at IS NULL;
END

SELECT @stageCompleted = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'COMPLETED' AND deleted_at IS NULL;
IF @stageCompleted IS NULL
BEGIN
    INSERT INTO dbo.onboarding_stage_definitions (company_id, stage_code, stage_name, description, sequence, is_final_stage, is_active, created_at)
    VALUES (NULL, 'COMPLETED', N'Completed', N'All onboarding requirements and statutory compliance completed.', 4, 1, 1, SYSDATETIMEOFFSET());
    SELECT @stageCompleted = id FROM dbo.onboarding_stage_definitions WHERE company_id IS NULL AND stage_code = 'COMPLETED' AND deleted_at IS NULL;
END

-- 7. Seed Task Templates (Global, company_id IS NULL)
-- Stage 1: Pre-Boarding
IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stagePreBoarding AND task_code = 'MAILBOX')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stagePreBoarding, 'MAILBOX', N'Create company mailbox', N'Create the company email account and mailbox for the new hire.', N'IT', N'IT', 1, -1, 1, 1, SYSDATETIMEOFFSET());

IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stagePreBoarding AND task_code = 'ASSETS')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stagePreBoarding, 'ASSETS', N'Issue equipment / review asset needs', N'Allocate workstation, laptop, access card, and necessary work equipment.', N'IT', N'IT', 1, 0, 2, 1, SYSDATETIMEOFFSET());

IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stagePreBoarding AND task_code = 'CONTRACT')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stagePreBoarding, 'CONTRACT', N'Sign employment contract', N'Verify signed appointment letter and employment agreement terms.', N'HR', N'HR', 1, 0, 3, 1, SYSDATETIMEOFFSET());

-- Stage 2: Day One
IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stageDayOne AND task_code = 'BANK')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stageDayOne, 'BANK', N'Collect bank details', N'Collect and verify employee bank account number and bank statement.', N'Finance', N'HR', 1, 0, 1, 1, SYSDATETIMEOFFSET());

IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stageDayOne AND task_code = 'EMERGENCY')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stageDayOne, 'EMERGENCY', N'Collect emergency contacts', N'Record primary next-of-kin contact person and contact numbers.', N'HR', N'HR', 1, 0, 2, 1, SYSDATETIMEOFFSET());

IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stageDayOne AND task_code = 'DEPENDANTS')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stageDayOne, 'DEPENDANTS', N'Review dependants', N'Review tax relief eligibility and family dependants (spouse, children).', N'HR', N'HR', 1, 0, 3, 1, SYSDATETIMEOFFSET());

-- Stage 3: Orientation
IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_task_templates WHERE stage_definition_id = @stageOrientation AND task_code = 'ORIENTATION')
    INSERT INTO dbo.onboarding_task_templates (company_id, stage_definition_id, task_code, task_name, description, category, owner_role, is_required, relative_due_days, sequence, is_active, created_at)
    VALUES (NULL, @stageOrientation, 'ORIENTATION', N'Orientation & onboarding tasks', N'Conduct company policies induction, departmental orientation, and complete remaining onboarding tasks.', N'HR', N'HR', 1, 7, 1, 1, SYSDATETIMEOFFSET());

-- 8. Backfill existing records (using dynamic SQL to prevent deferred column compilation errors)
EXEC(N'UPDATE target
SET target.stage_definition_id = tmpl.stage_definition_id,
    target.category = tmpl.category,
    target.sequence = tmpl.sequence
FROM dbo.onboarding_tasks AS target
JOIN dbo.onboarding_task_templates AS tmpl ON target.task_code = tmpl.task_code
WHERE target.stage_definition_id IS NULL;');

DECLARE @sqlTasks nvarchar(max) = N'UPDATE dbo.onboarding_tasks
SET stage_definition_id = CASE 
        WHEN task_code IN (''DOC_VERIFY'', ''SYSTEM_ACCESS'') THEN ' + CAST(@stagePreBoarding AS nvarchar(20)) + N'
        WHEN task_code IN (''BANK_SETUP'') THEN ' + CAST(@stageDayOne AS nvarchar(20)) + N'
        ELSE ' + CAST(@stagePreBoarding AS nvarchar(20)) + N' END,
    category = CASE
        WHEN task_code IN (''SYSTEM_ACCESS'') THEN N''IT''
        WHEN task_code IN (''BANK_SETUP'') THEN N''Finance''
        ELSE N''HR'' END
WHERE stage_definition_id IS NULL;';
EXEC(@sqlTasks);

DECLARE @sqlCases nvarchar(max) = N'UPDATE dbo.onboarding_cases
SET current_stage_id = CASE
    WHEN completed_at IS NOT NULL THEN ' + CAST(@stageCompleted AS nvarchar(20)) + N'
    ELSE ' + CAST(@stagePreBoarding AS nvarchar(20)) + N' END
WHERE current_stage_id IS NULL;';
EXEC(@sqlCases);

COMMIT TRANSACTION;
