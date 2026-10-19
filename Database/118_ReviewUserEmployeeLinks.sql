/* READ-ONLY review. This is NOT a migration or permission/account-linking script.
   No passwords, protected personal data or salary amounts are returned.
   Compare candidates with authoritative HR identity evidence before approving links.
   Position names, generic email names and matching IDs are not proof of identity. */
SET NOCOUNT ON;
DECLARE @Today date=CONVERT(date,SYSUTCDATETIME());
DECLARE @PeriodStart date=DATEFROMPARTS(YEAR(@Today),MONTH(@Today),1);
DECLARE @PeriodEnd date=EOMONTH(@Today);

-- Includes deleted/inactive users, so no unlinked account is silently omitted.
SELECT u.id AS UserId,u.email AS Email,u.employee_id AS EmployeeId,u.is_active AS IsActive,
 u.deleted_at AS DeletedAt,CAST(CASE WHEN u.locked_at IS NULL THEN 0 ELSE 1 END AS bit) AS IsLocked,
 u.must_change_password AS MustChangePassword,s.value_code AS StatusCode,
 CASE WHEN u.employee_id IS NULL THEN 'UNLINKED' ELSE 'BROKEN EMPLOYEE REFERENCE' END AS LinkIssue,
 (SELECT STRING_AGG(CONCAT(r.role_code,
    CASE WHEN r.is_active=0 OR r.deleted_at IS NOT NULL OR ur.valid_from>@Today OR ur.valid_until<@Today
      THEN ' [inactive membership]' ELSE '' END),', ')
  FROM dbo.user_roles ur JOIN dbo.roles r ON r.id=ur.role_id WHERE ur.user_id=u.id) AS AssignedRoles,
 (SELECT STRING_AGG(CONVERT(nvarchar(30),a.company_id),',') FROM dbo.user_company_access a WHERE a.user_id=u.id) AS ExplicitCompanyIds
FROM dbo.users u LEFT JOIN dbo.reference_values s ON s.id=u.status_id
WHERE u.employee_id IS NULL OR NOT EXISTS(SELECT 1 FROM dbo.employees e WHERE e.id=u.employee_id)
ORDER BY u.id;

-- Candidate pool, not proposed or approved identity matches. Never automatically link.
SELECT e.id AS EmployeeId,e.employee_no AS EmployeeNo,e.full_name AS FullName,e.company_id AS CompanyId,
 e.is_active AS IsActive,p.position_title AS PositionTitle,
 (SELECT COUNT(*) FROM dbo.EmployeeSalary s WHERE s.EmployeeID=e.id AND s.IsActive=1
   AND s.BasicSalary>0 AND s.EffectiveFrom<=@PeriodEnd AND (s.EffectiveTo IS NULL OR s.EffectiveTo>=@PeriodStart)) AS PayrollSalaryMatches
FROM dbo.employees e LEFT JOIN dbo.positions p ON p.id=e.position_id
WHERE e.deleted_at IS NULL AND NOT EXISTS(SELECT 1 FROM dbo.users u WHERE u.employee_id=e.id AND u.deleted_at IS NULL)
ORDER BY e.company_id,e.id;

-- Platform administrator payroll prerequisites; mirrors the existing salary-based
-- payroll selection. Selection does not depend on the user's administrative role.
SELECT u.id AS UserId,u.email AS Email,u.employee_id AS EmployeeId,e.employee_no AS EmployeeNo,
 e.full_name AS FullName,e.company_id AS CompanyId,e.is_active AS StaffActive,e.deleted_at AS StaffDeleted,
 CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.EmployeeSalary s WHERE s.EmployeeID=e.id AND s.IsActive=1
    AND s.BasicSalary>0 AND s.EffectiveFrom<=@PeriodEnd AND (s.EffectiveTo IS NULL OR s.EffectiveTo>=@PeriodStart))
   THEN 1 ELSE 0 END AS bit) AS MatchesCurrentPayrollSalaryFilter
FROM dbo.users u LEFT JOIN dbo.employees e ON e.id=u.employee_id
WHERE u.deleted_at IS NULL AND EXISTS(SELECT 1 FROM dbo.user_roles ur JOIN dbo.roles r ON r.id=ur.role_id
 WHERE ur.user_id=u.id AND r.role_code IN('SYSTEM_DEVELOPER','SUPER_ADMIN') AND r.is_active=1
  AND r.deleted_at IS NULL AND ur.valid_from<=@Today AND (ur.valid_until IS NULL OR ur.valid_until>=@Today))
ORDER BY u.id;

-- Existing links requiring review (do not replace them automatically).
SELECT e.id AS EmployeeId,e.employee_no AS EmployeeNo,e.full_name AS FullName,COUNT_BIG(*) AS ActiveLoginCount
FROM dbo.users u JOIN dbo.employees e ON e.id=u.employee_id
WHERE u.is_active=1 AND u.deleted_at IS NULL GROUP BY e.id,e.employee_no,e.full_name HAVING COUNT_BIG(*)>1;
