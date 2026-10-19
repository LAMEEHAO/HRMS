/* Read-only. Compare with recorded pre-migration inventory; no secrets/amounts. */
SELECT 'users' AS RecordType, COUNT_BIG(*) AS Records FROM dbo.users
UNION ALL SELECT 'employees', COUNT_BIG(*) FROM dbo.employees
UNION ALL SELECT 'audit_logs', COUNT_BIG(*) FROM dbo.audit_logs;
SELECT name, is_disabled FROM sys.triggers WHERE name IN ('TR_audit_logs_append_only','TR_payroll_audit_append_only');
SELECT OBJECT_NAME(parent_object_id) AS TableName, name, is_disabled, is_not_trusted
FROM sys.foreign_keys WHERE OBJECT_NAME(parent_object_id) LIKE 'emergency[_]%';
SELECT UserId,CompanyId,CanOperate,CanApprove,Tasks,IsActive,ValidFrom,ValidUntil,ApprovedByUserId
FROM dbo.emergency_access_grants;
SELECT Id,UserId,EmployeeId,CompanyId,ApproverUserId,ApproverEmployeeId,State,Tasks,RequestedAt,ActivatedAt,ExpiresAt,TerminatedAt
FROM dbo.emergency_access_sessions;
/* No auto-linking: individually verify these existing accounts with HR before any
   employee mapping. Administrative role does not establish payroll eligibility. */
SELECT u.id AS UserId,u.employee_id AS EmployeeId,r.role_code AS RoleCode
FROM dbo.users u JOIN dbo.user_roles ur ON ur.user_id=u.id JOIN dbo.roles r ON r.id=ur.role_id
WHERE r.role_code IN ('SYSTEM_DEVELOPER','SUPER_ADMIN') AND u.deleted_at IS NULL;
