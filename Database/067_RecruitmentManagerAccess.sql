SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
-- The existing combined manager/supervisor role is not named MANAGER or SUPERVISOR.
-- Insert missing defaults once; never overwrite an administrator's existing grants.
IF NOT EXISTS(SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='RECRUITMENT_MANAGER_ACCESS_V2')
BEGIN
 DECLARE @scopes TABLE(company_id bigint NULL); INSERT @scopes VALUES(NULL);
 INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;
 INSERT dbo.role_module_permissions(company_id,role_id,module_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
 SELECT s.company_id,r.id,m.id,1,m.supports_create,1,0,0,0,0
 FROM @scopes s CROSS JOIN dbo.roles r CROSS JOIN dbo.modules m
 WHERE r.role_code='MANAGER_SUPERVISOR' AND r.deleted_at IS NULL AND m.deleted_at IS NULL AND m.module_code IN('HIRING_REQUESTS','MY_INTERVIEWS')
 AND NOT EXISTS(SELECT 1 FROM dbo.role_module_permissions p WHERE p.role_id=r.id AND p.module_id=m.id AND (p.company_id=s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));
 INSERT dbo.hrms_setup_versions(version_key) VALUES('RECRUITMENT_MANAGER_ACCESS_V2');
END;
COMMIT;
