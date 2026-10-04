/* Additive lifecycle support. Existing ambiguous employee data is reported, never guessed. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.employees','probation_end_date') IS NULL
    ALTER TABLE dbo.employees ADD probation_end_date date NULL;
IF COL_LENGTH('dbo.employees','service_continuity_date') IS NULL
    ALTER TABLE dbo.employees ADD service_continuity_date date NULL;

DECLARE @type bigint = (SELECT id FROM dbo.reference_types WHERE type_code='EMPLOYMENT_STATUS' AND deleted_at IS NULL);
IF @type IS NULL THROW 54100, 'EMPLOYMENT_STATUS is missing.', 1;
INSERT dbo.reference_values (id,reference_type_id,company_id,value_code,value_name,sort_order,is_system,is_active,created_at)
SELECT NEXT VALUE FOR dbo.seq_reference_values,@type,NULL,s.code,s.name,s.sort_order,1,1,sysdatetimeoffset()
FROM (VALUES ('CONFIRMED',N'Confirmed',3),('NOTICE',N'Notice',4),('ENDED',N'Ended',7)) s(code,name,sort_order)
WHERE NOT EXISTS (SELECT 1 FROM dbo.reference_values r WHERE r.reference_type_id=@type AND r.company_id IS NULL AND r.value_code=s.code);
/* Preserve historical ACTIVE/INACTIVE references. New writes accept only explicit lifecycle states. */
UPDATE dbo.reference_values SET is_active=0,updated_at=sysdatetimeoffset()
WHERE reference_type_id=@type AND value_code IN ('ACTIVE','INACTIVE') AND is_active=1;

/* Missing standard grades are added; existing codes, positions and history are not renamed. */
INSERT dbo.job_grades (id,grade_code,grade_name,grade_level,is_active,created_at)
SELECT NEXT VALUE FOR dbo.seq_job_grades,s.code,s.name,s.level,1,sysdatetimeoffset()
FROM (VALUES ('E4',N'Administrator / Junior-level staff',1),('E3',N'Executive / Associate',2),
 ('E2',N'Senior Executive',3),('E1',N'Supervisor / Senior professional',4),('M3',N'Assistant Manager',5),
 ('M2',N'Manager / Senior Manager',6),('M1',N'Head of Department / Principal',7),('SM',N'Senior Management / Director',8)) s(code,name,level)
WHERE NOT EXISTS (SELECT 1 FROM dbo.job_grades g WHERE g.grade_code=s.code);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employee_assignment_history') AND name='UX_assignment_open')
 AND NOT EXISTS (SELECT employee_id FROM dbo.employee_assignment_history WHERE effective_to IS NULL AND deleted_at IS NULL GROUP BY employee_id HAVING COUNT(*)>1)
 CREATE UNIQUE INDEX UX_assignment_open ON dbo.employee_assignment_history(employee_id) WHERE effective_to IS NULL AND deleted_at IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employees') AND name='UX_employee_company_root')
 AND NOT EXISTS (SELECT company_id FROM dbo.employees WHERE superior_id IS NULL AND is_active=1 AND deleted_at IS NULL GROUP BY company_id HAVING COUNT(*)>1)
 CREATE UNIQUE INDEX UX_employee_company_root ON dbo.employees(company_id) WHERE superior_id IS NULL AND is_active=1 AND deleted_at IS NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.branches') AND name='UX_branch_head_office')
 AND NOT EXISTS (SELECT company_id FROM dbo.branches WHERE is_head_office=1 AND is_active=1 AND deleted_at IS NULL GROUP BY company_id HAVING COUNT(*)>1)
 CREATE UNIQUE INDEX UX_branch_head_office ON dbo.branches(company_id) WHERE is_head_office=1 AND is_active=1 AND deleted_at IS NULL;
COMMIT;
GO
CREATE OR ALTER VIEW dbo.hrms_employee_integrity_issues AS
SELECT e.company_id, e.id employee_id, 'REPORTING_ROOT' issue_code, N'Multiple active top-level employees; HR must select the company leader.' issue
FROM dbo.employees e WHERE e.is_active=1 AND e.deleted_at IS NULL AND e.superior_id IS NULL
 AND (SELECT COUNT(*) FROM dbo.employees r WHERE r.company_id=e.company_id AND r.is_active=1 AND r.deleted_at IS NULL AND r.superior_id IS NULL)>1
UNION ALL
SELECT e.company_id,e.id,'OPEN_ASSIGNMENT',N'Multiple open assignment history rows require reconciliation.'
FROM dbo.employees e WHERE e.deleted_at IS NULL AND (SELECT COUNT(*) FROM dbo.employee_assignment_history h WHERE h.employee_id=e.id AND h.effective_to IS NULL AND h.deleted_at IS NULL)>1
UNION ALL
SELECT e.company_id,e.id,'LEGACY_STATUS',N'Legacy or inconsistent status; review employment status before the next lifecycle action.'
FROM dbo.employees e LEFT JOIN dbo.reference_values s ON s.id=e.status_id
WHERE e.deleted_at IS NULL AND (s.value_code IS NULL OR s.value_code IN ('ACTIVE','INACTIVE')
 OR (e.is_active=1 AND s.value_code IN ('RESIGNED','TERMINATED','ENDED')) OR (e.is_active=0 AND s.value_code IN ('PROBATION','CONFIRMED','NOTICE')))
UNION ALL
SELECT e.company_id,e.id,'ASSIGNMENT',N'Employment assignment does not match active company reference records.'
FROM dbo.employees e JOIN dbo.positions p ON p.id=e.position_id JOIN dbo.departments d ON d.id=e.department_id JOIN dbo.branches b ON b.id=e.branch_id
WHERE e.deleted_at IS NULL AND e.is_active=1 AND (p.company_id<>e.company_id OR d.company_id<>e.company_id OR b.company_id<>e.company_id
 OR p.department_id<>e.department_id OR p.job_grade_id<>e.job_grade_id OR p.is_active=0 OR d.is_active=0 OR b.is_active=0)
UNION ALL
SELECT e.company_id,e.id,'SUPERIOR',N'Supervisor is inactive, deleted, outside the company or the employee themself.'
FROM dbo.employees e LEFT JOIN dbo.employees s ON s.id=e.superior_id
WHERE e.is_active=1 AND e.deleted_at IS NULL AND e.superior_id IS NOT NULL
AND (s.id IS NULL OR s.company_id<>e.company_id OR s.is_active=0 OR s.deleted_at IS NOT NULL OR s.id=e.id);
GO
