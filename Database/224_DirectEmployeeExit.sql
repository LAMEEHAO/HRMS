/* Allow active employees to have no supervisor after completing an exit. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DROP INDEX IF EXISTS UX_employee_company_root ON dbo.employees;
EXEC(N'
CREATE OR ALTER VIEW dbo.hrms_employee_integrity_issues AS
SELECT e.company_id, e.id employee_id, ''UNASSIGNED_SUPERVISOR'' issue_code, N''No supervisor assigned.'' issue
FROM dbo.employees e LEFT JOIN dbo.positions p ON p.id=e.position_id AND p.company_id=e.company_id
WHERE e.is_active=1 AND e.deleted_at IS NULL AND e.superior_id IS NULL
 AND (p.reports_to_position_id IS NOT NULL OR EXISTS (
    SELECT 1 FROM dbo.employees r WHERE r.company_id=e.company_id AND r.id<>e.id
      AND r.is_active=1 AND r.deleted_at IS NULL AND r.superior_id IS NULL))
UNION ALL
SELECT e.company_id,e.id,''OPEN_ASSIGNMENT'',N''Multiple open assignment history rows require reconciliation.''
FROM dbo.employees e WHERE e.deleted_at IS NULL AND (SELECT COUNT(*) FROM dbo.employee_assignment_history h WHERE h.employee_id=e.id AND h.effective_to IS NULL AND h.deleted_at IS NULL)>1
UNION ALL
SELECT e.company_id,e.id,''LEGACY_STATUS'',N''Legacy or inconsistent status; review employment status before the next lifecycle action.''
FROM dbo.employees e LEFT JOIN dbo.reference_values s ON s.id=e.status_id
WHERE e.deleted_at IS NULL AND (s.value_code IS NULL OR s.value_code IN (''ACTIVE'',''INACTIVE'')
 OR (e.is_active=1 AND s.value_code IN (''RESIGNED'',''TERMINATED'',''ENDED'')) OR (e.is_active=0 AND s.value_code IN (''PROBATION'',''CONFIRMED'',''NOTICE'')))
UNION ALL
SELECT e.company_id,e.id,''ASSIGNMENT'',N''Employment assignment does not match active company reference records.''
FROM dbo.employees e JOIN dbo.positions p ON p.id=e.position_id JOIN dbo.departments d ON d.id=e.department_id JOIN dbo.branches b ON b.id=e.branch_id
WHERE e.deleted_at IS NULL AND e.is_active=1 AND (p.company_id<>e.company_id OR d.company_id<>e.company_id OR b.company_id<>e.company_id
 OR p.department_id<>e.department_id OR p.job_grade_id<>e.job_grade_id OR p.is_active=0 OR d.is_active=0 OR b.is_active=0)
UNION ALL
SELECT e.company_id,e.id,''SUPERIOR'',N''Supervisor is inactive, deleted, outside the company or the employee themself.''
FROM dbo.employees e LEFT JOIN dbo.employees s ON s.id=e.superior_id
WHERE e.is_active=1 AND e.deleted_at IS NULL AND e.superior_id IS NOT NULL
AND (s.id IS NULL OR s.company_id<>e.company_id OR s.is_active=0 OR s.deleted_at IS NOT NULL OR s.id=e.id);
');
COMMIT TRANSACTION;
