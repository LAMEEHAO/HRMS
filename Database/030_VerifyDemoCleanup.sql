SET NOCOUNT ON;
IF EXISTS(SELECT 1 FROM dbo.users u JOIN dbo.employees e ON e.id=u.employee_id
 JOIN(VALUES('hr.manager@hrms.local','HQ9'),('manager.supervisor@hrms.local','HQ10'),('employee@hrms.local','HQ11'))s(email,employee_no)
 ON LOWER(u.email)=s.email AND e.employee_no=s.employee_no WHERE u.deleted_at IS NULL)
 THROW 54500,'A reviewed demo account remains linked to its placeholder employee.',1;
IF EXISTS(SELECT 1 FROM dbo.users u WHERE u.email IN('hr.manager@hrms.local','manager.supervisor@hrms.local','employee@hrms.local') AND u.deleted_at IS NULL AND u.employee_id IS NULL
 AND NOT EXISTS(SELECT 1 FROM dbo.user_company_access a JOIN dbo.companies c ON c.id=a.company_id WHERE a.user_id=u.id AND c.is_active=1 AND c.deleted_at IS NULL AND (a.valid_from IS NULL OR a.valid_from<=CAST(SYSUTCDATETIME()AS date))AND(a.valid_until IS NULL OR a.valid_until>=CAST(SYSUTCDATETIME()AS date))))
 THROW 54501,'A detached demo account is missing current company access.',1;
PRINT 'Demo account cleanup and retained company access verified.';
GO
