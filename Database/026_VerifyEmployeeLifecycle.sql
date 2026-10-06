SET NOCOUNT ON;
IF COL_LENGTH('dbo.employees','probation_end_date') IS NULL OR COL_LENGTH('dbo.employees','service_continuity_date') IS NULL
 THROW 54200, 'Lifecycle employee columns missing.', 1;
IF OBJECT_ID('dbo.hrms_employee_integrity_issues','V') IS NULL THROW 54201, 'Employee integrity report is missing.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.reference_values r JOIN dbo.reference_types t ON t.id=r.reference_type_id WHERE t.type_code='EMPLOYMENT_STATUS' AND r.value_code='NOTICE' AND r.is_active=1)
 THROW 54202, 'Lifecycle statuses missing.', 1;
SELECT * FROM dbo.hrms_employee_integrity_issues ORDER BY company_id,employee_id,issue_code;
SELECT p.company_id,p.id position_id,p.position_title,p.headcount_limit,COUNT(e.id) occupied
FROM dbo.positions p JOIN dbo.employees e ON e.position_id=p.id AND e.is_active=1 AND e.deleted_at IS NULL
GROUP BY p.company_id,p.id,p.position_title,p.headcount_limit HAVING COUNT(e.id)>p.headcount_limit;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='UX_employee_company_root' AND object_id=OBJECT_ID('dbo.employees'))
 PRINT 'ACTION REQUIRED: reporting roots must be reconciled before UX_employee_company_root can be installed. Rerun 025 afterwards.';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name='UX_assignment_open' AND object_id=OBJECT_ID('dbo.employee_assignment_history'))
 PRINT 'ACTION REQUIRED: duplicate open assignments must be reconciled before UX_assignment_open can be installed.';
PRINT 'Lifecycle schema verified. Review the integrity results for existing data requiring HR decisions.';
GO
