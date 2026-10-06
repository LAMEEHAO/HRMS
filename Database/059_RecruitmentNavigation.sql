SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @parent bigint=(SELECT parent_module_id FROM dbo.modules WHERE route_slug='recruitment-management' AND deleted_at IS NULL);
IF @parent IS NULL THROW 55250,'The consolidated Recruitment Management module must exist first.',1;
DECLARE @pages TABLE(code varchar(60),name nvarchar(100),slug varchar(100),sort int,scope varchar(20),approve bit);
INSERT @pages VALUES('HIRING_REQUESTS','Hiring Requests','hiring-requests',10,'TEAM',1),('MY_INTERVIEWS','My Interviews','my-interviews',20,'SELF',0);
-- Never resurrect administrator-deleted modules or overwrite existing permissions.
INSERT dbo.modules(module_code,module_name,parent_module_id,sort_order,is_active,created_at,module_type,route_slug,supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope)
SELECT p.code,p.name,@parent,p.sort,1,SYSDATETIMEOFFSET(),'PAGE',p.slug,CASE WHEN p.approve=1 THEN 1 ELSE 0 END,1,0,p.approve,0,0,1,'COMPANY',p.scope
FROM @pages p WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=p.code);
IF NOT EXISTS(SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_WORKFLOW_NAV_V1')
BEGIN
 DECLARE @scopes TABLE(company_id bigint NULL); INSERT @scopes VALUES(NULL); INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;
 INSERT dbo.role_module_permissions(company_id,role_id,module_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
 SELECT s.company_id,r.id,m.id,1,m.supports_create,1,0,CASE WHEN r.role_code IN('SUPER_ADMIN','HR_MANAGER') THEN m.supports_approve ELSE 0 END,0,0
 FROM @scopes s CROSS JOIN dbo.roles r CROSS JOIN dbo.modules m
 WHERE r.deleted_at IS NULL AND m.deleted_at IS NULL AND m.module_code IN('HIRING_REQUESTS','MY_INTERVIEWS')
 AND (r.role_code IN('SUPER_ADMIN','HR_MANAGER','MANAGER','SUPERVISOR') OR (r.role_code='EMPLOYEE' AND m.module_code='MY_INTERVIEWS'))
 AND NOT EXISTS(SELECT 1 FROM dbo.role_module_permissions p WHERE p.role_id=r.id AND p.module_id=m.id AND (p.company_id=s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));
 INSERT dbo.hrms_setup_versions(version_key) VALUES('RECRUITMENT_WORKFLOW_NAV_V1');
END;
COMMIT;
