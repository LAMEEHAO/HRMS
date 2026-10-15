SET NOCOUNT ON;

IF OBJECT_ID('dbo.onboarding_stage_definitions', 'U') IS NULL
    OR OBJECT_ID('dbo.onboarding_task_templates', 'U') IS NULL
    THROW 55995, 'Missing onboarding_stage_definitions or onboarding_task_templates tables.', 1;

IF COL_LENGTH('dbo.onboarding_cases', 'current_stage_id') IS NULL
    THROW 55996, 'Missing current_stage_id column in dbo.onboarding_cases.', 1;

IF COL_LENGTH('dbo.onboarding_tasks', 'stage_definition_id') IS NULL
    OR COL_LENGTH('dbo.onboarding_tasks', 'category') IS NULL
    OR COL_LENGTH('dbo.onboarding_tasks', 'sequence') IS NULL
    THROW 55997, 'Missing stage_definition_id, category, or sequence columns in dbo.onboarding_tasks.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.onboarding_stage_definitions WHERE stage_code = 'PRE_BOARDING')
    OR NOT EXISTS (SELECT 1 FROM dbo.onboarding_stage_definitions WHERE stage_code = 'COMPLETED')
    THROW 55998, 'System default onboarding stages were not created.', 1;

IF (SELECT COUNT(*) FROM dbo.onboarding_task_templates) < 7
    THROW 55999, 'System default onboarding task templates are missing.', 1;
