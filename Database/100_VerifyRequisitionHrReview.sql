SET NOCOUNT ON;
IF OBJECT_ID('dbo.requisition_hr_rules','U') IS NULL OR OBJECT_ID('dbo.requisition_hr_routes','U') IS NULL OR OBJECT_ID('dbo.requisition_hr_events','U') IS NULL
    THROW 56000, 'HR review tables are missing.', 1;
IF NOT EXISTS(SELECT 1 FROM sys.extended_properties WHERE major_id=OBJECT_ID('dbo.requisition_hr_routes') AND minor_id=0 AND name='HRMS_WorkflowVersion' AND CONVERT(nvarchar(100),value)='HR_REVIEW_V1')
    THROW 56001, 'HR review workflow activation marker missing.', 1;
IF NOT EXISTS(SELECT 1 FROM dbo.reference_values v JOIN dbo.reference_types t ON t.id=v.reference_type_id WHERE t.type_code='REQUISITION_STATUS' AND v.value_code='RETURNED' AND v.company_id IS NULL AND v.is_active=1 AND v.deleted_at IS NULL)
    THROW 56002, 'Returned requisition status missing.', 1;
IF EXISTS(SELECT 1 FROM dbo.requisition_hr_routes h JOIN dbo.job_requisitions r ON r.id=h.requisition_id WHERE h.company_id<>r.company_id)
    THROW 56003, 'Cross-company review route detected.', 1;
IF EXISTS(SELECT 1 FROM dbo.requisition_hr_rules h JOIN dbo.departments d ON d.id=h.department_id WHERE h.company_id<>d.company_id)
    THROW 56004, 'Cross-company review configuration detected.', 1;
SELECT COUNT(*) AS new_workflow_routes FROM dbo.requisition_hr_routes;
