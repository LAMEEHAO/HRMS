SET NOCOUNT ON;

IF COL_LENGTH('dbo.requisition_hr_rules', 'step1_role_id') IS NULL
    THROW 55993, 'Expected step1_role_id on requisition_hr_rules.', 1;

IF COL_LENGTH('dbo.requisition_hr_rules', 'step2_role_id') IS NULL
    THROW 55994, 'Expected step2_role_id on requisition_hr_rules.', 1;

IF COL_LENGTH('dbo.requisition_hr_routes', 'step1_role_id') IS NULL
    THROW 55995, 'Expected step1_role_id on requisition_hr_routes.', 1;

IF COL_LENGTH('dbo.requisition_hr_routes', 'step2_role_id') IS NULL
    THROW 55996, 'Expected step2_role_id on requisition_hr_routes.', 1;

PRINT 'Requisition two-step user group approval columns verified.';
