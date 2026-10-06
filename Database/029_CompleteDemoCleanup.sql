/* Finish the reviewed demo cleanup. Exact seed identities only; no real records are guessed. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @now datetimeoffset=SYSDATETIMEOFFSET();
DECLARE @demo TABLE(user_id bigint,employee_id bigint,company_id bigint);
INSERT @demo
SELECT u.id,e.id,e.company_id FROM dbo.users u JOIN dbo.employees e ON e.id=u.employee_id
JOIN (VALUES ('hr.manager@hrms.local','HQ9',N'HR Manager'),('manager.supervisor@hrms.local','HQ10',N'Manager / Supervisor'),('employee@hrms.local','HQ11',N'Employee')) s(email,employee_no,full_name)
 ON LOWER(u.email)=s.email AND e.employee_no=s.employee_no AND e.full_name=s.full_name
WHERE u.deleted_at IS NULL AND e.deleted_at IS NULL;
INSERT dbo.user_company_access(user_id,company_id,is_default,valid_from)
SELECT d.user_id,d.company_id,CASE WHEN EXISTS(SELECT 1 FROM dbo.user_company_access a WHERE a.user_id=d.user_id AND a.is_default=1)THEN 0 ELSE 1 END,CAST(@now AS date)
FROM @demo d WHERE NOT EXISTS(SELECT 1 FROM dbo.user_company_access a WHERE a.user_id=d.user_id AND a.company_id=d.company_id);
UPDATE u SET employee_id=NULL,updated_at=@now FROM dbo.users u JOIN @demo d ON d.user_id=u.id;
/* Retain a placeholder employee if operational data still depends on it. */
UPDATE e SET is_active=0,deleted_at=@now,updated_at=@now FROM dbo.employees e JOIN @demo d ON d.employee_id=e.id
WHERE NOT EXISTS(SELECT 1 FROM dbo.employees s WHERE s.superior_id=e.id AND s.is_active=1 AND s.deleted_at IS NULL)
AND NOT EXISTS(SELECT 1 FROM dbo.departments x WHERE x.department_head_id=e.id AND x.deleted_at IS NULL)
AND NOT EXISTS(SELECT 1 FROM dbo.branches x WHERE x.site_manager_id=e.id AND x.deleted_at IS NULL)
AND NOT EXISTS(SELECT 1 FROM dbo.users x WHERE x.employee_id=e.id AND x.deleted_at IS NULL);
UPDATE h SET deleted_at=@now,updated_at=@now FROM dbo.employee_assignment_history h JOIN @demo d ON d.employee_id=h.employee_id
JOIN dbo.employees e ON e.id=d.employee_id WHERE e.deleted_at=@now AND h.deleted_at IS NULL;
INSERT dbo.audit_logs(user_id,company_id,action_type_id,entity_type,entity_id,action_description,request_id,metadata_json,created_at)
SELECT NULL,d.company_id,NULL,'UserAccount',d.user_id,N'Detached exact demo account from placeholder employee; preserved company access.','DATABASE_SETUP_029',CONCAT('{"employeeId":',d.employee_id,'}'),@now FROM @demo d;
/* The staff-managed applicant workflow needs no Candidate login role. Preserve any assigned role. */
UPDATE r SET is_active=0,updated_at=@now FROM dbo.roles r
WHERE r.role_code IN('CANDIDATE','BUILDING_MANAGER','STAFF_TECHNICIAN','RESIDENT') AND r.is_active=1 AND r.deleted_at IS NULL
AND NOT EXISTS(SELECT 1 FROM dbo.user_roles u WHERE u.role_id=r.id AND (u.valid_until IS NULL OR u.valid_until>=CAST(@now AS date)));
SELECT e.employee_no,'Preserved: operational dependencies require HR review' AS result FROM dbo.employees e JOIN @demo d ON d.employee_id=e.id WHERE e.deleted_at IS NULL;
COMMIT;
PRINT 'Exact demo account cleanup completed; no user accounts or real employees were deleted.';
GO
