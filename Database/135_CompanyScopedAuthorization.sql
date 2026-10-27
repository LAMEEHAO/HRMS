/* Manual deployment only. Never invoked by startup or setup-database.sh.
   Review docs/company-authorization-design-preview-2026-10-27.md and backup first.
   Explicit approval, in this connection:
   EXEC sys.sp_set_session_context @key=N'ApproveCompanyScopedAuthorization',@value=1;
   Legacy memberships and permission rows are retained unchanged. */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveCompanyScopedAuthorization')),0)<>1
    THROW 56101,'Separate company-authorization migration approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56102,'Unexpected database; verify the deployment target.',1;
IF OBJECT_ID('dbo.user_roles','U') IS NULL OR OBJECT_ID('dbo.modules','U') IS NULL
    THROW 56103,'Existing HRMS schema is required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @lock int;
 EXEC @lock=sys.sp_getapplock @Resource=N'HRMS:CompanyAuthorization',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=15000;
 IF @lock<0 THROW 56104,'Authorization deployment is busy.',1;
 IF OBJECT_ID('dbo.company_authorization_migrations','U') IS NULL
  CREATE TABLE dbo.company_authorization_migrations(version int NOT NULL PRIMARY KEY,applied_at datetimeoffset NOT NULL,
   deployed_by nvarchar(128) NOT NULL,legacy_memberships_hash varbinary(32) NOT NULL,permission_snapshot nvarchar(max) NOT NULL);
 IF EXISTS(SELECT 1 FROM dbo.company_authorization_migrations WHERE version=1)
 BEGIN
  COMMIT; PRINT 'Company authorization V1 already applied; memberships and permissions not reseeded.'; RETURN;
 END;
 IF OBJECT_ID('dbo.user_company_roles','U') IS NOT NULL OR OBJECT_ID('dbo.user_platform_roles','U') IS NOT NULL
  THROW 56105,'Partially existing scoped stores require manual review; no overwrite performed.',1;
 DECLARE @legacy nvarchar(max)=(SELECT * FROM dbo.user_roles ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
 DECLARE @permissions nvarchar(max)=(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
 DECLARE @maxId bigint=ISNULL((SELECT MAX(id) FROM dbo.user_roles),0)+1;
 IF OBJECT_ID('dbo.seq_user_company_roles','SO') IS NULL
 BEGIN
  DECLARE @sequence nvarchar(max)=N'CREATE SEQUENCE dbo.seq_user_company_roles AS bigint START WITH '+CONVERT(nvarchar(30),@maxId)+N' INCREMENT BY 1';
  EXEC sys.sp_executesql @sequence;
 END;
 IF OBJECT_ID('dbo.seq_user_platform_roles','SO') IS NULL
  CREATE SEQUENCE dbo.seq_user_platform_roles AS bigint START WITH 1 INCREMENT BY 1;
 CREATE TABLE dbo.user_company_roles(
  id bigint NOT NULL CONSTRAINT DF_user_company_roles_id DEFAULT(NEXT VALUE FOR dbo.seq_user_company_roles) PRIMARY KEY,
  user_id bigint NOT NULL REFERENCES dbo.users(id),role_id bigint NOT NULL REFERENCES dbo.roles(id),
  company_id bigint NOT NULL REFERENCES dbo.companies(id),is_primary bit NOT NULL,
  valid_from date NOT NULL,valid_until date NULL,legacy_user_role_id bigint NULL,
  CONSTRAINT UQ_user_company_roles UNIQUE(user_id,role_id,company_id),
  CONSTRAINT CK_user_company_roles_dates CHECK(valid_until IS NULL OR valid_until>=valid_from));
 CREATE TABLE dbo.user_platform_roles(
  id bigint NOT NULL CONSTRAINT DF_user_platform_roles_id DEFAULT(NEXT VALUE FOR dbo.seq_user_platform_roles) PRIMARY KEY,
  user_id bigint NOT NULL REFERENCES dbo.users(id),role_id bigint NOT NULL REFERENCES dbo.roles(id),is_primary bit NOT NULL,
  valid_from date NOT NULL,valid_until date NULL,legacy_user_role_id bigint NULL,
  CONSTRAINT UQ_user_platform_roles UNIQUE(user_id,role_id),
  CONSTRAINT CK_user_platform_roles_dates CHECK(valid_until IS NULL OR valid_until>=valid_from));
 INSERT dbo.user_company_roles(id,user_id,role_id,company_id,is_primary,valid_from,valid_until,legacy_user_role_id)
 SELECT ur.id,ur.user_id,ur.role_id,e.company_id,ur.is_primary,ur.valid_from,ur.valid_until,ur.id
 FROM dbo.user_roles ur JOIN dbo.users u ON u.id=ur.user_id JOIN dbo.employees e ON e.id=u.employee_id
 JOIN dbo.companies c ON c.id=e.company_id
 WHERE u.is_active=1 AND u.deleted_at IS NULL AND e.deleted_at IS NULL AND c.is_active=1 AND c.deleted_at IS NULL;
 INSERT dbo.user_company_roles(user_id,role_id,company_id,is_primary,valid_from,valid_until,legacy_user_role_id)
 SELECT ur.user_id,ur.role_id,g.company_id,ur.is_primary,
  CASE WHEN g.valid_from IS NOT NULL AND g.valid_from>ur.valid_from THEN g.valid_from ELSE ur.valid_from END,
  CASE WHEN ur.valid_until IS NULL THEN g.valid_until WHEN g.valid_until IS NULL THEN ur.valid_until
       WHEN ur.valid_until<g.valid_until THEN ur.valid_until ELSE g.valid_until END,ur.id
 FROM dbo.user_roles ur JOIN dbo.users u ON u.id=ur.user_id JOIN dbo.user_company_access g ON g.user_id=u.id
 JOIN dbo.companies c ON c.id=g.company_id
 WHERE u.is_active=1 AND u.deleted_at IS NULL AND c.is_active=1 AND c.deleted_at IS NULL
 AND (CASE WHEN ur.valid_until IS NULL THEN g.valid_until WHEN g.valid_until IS NULL THEN ur.valid_until WHEN ur.valid_until<g.valid_until THEN ur.valid_until ELSE g.valid_until END IS NULL
      OR CASE WHEN ur.valid_until IS NULL THEN g.valid_until WHEN g.valid_until IS NULL THEN ur.valid_until WHEN ur.valid_until<g.valid_until THEN ur.valid_until ELSE g.valid_until END
       >=CASE WHEN g.valid_from IS NOT NULL AND g.valid_from>ur.valid_from THEN g.valid_from ELSE ur.valid_from END)
 AND NOT EXISTS(SELECT 1 FROM dbo.user_company_roles x WHERE x.user_id=ur.user_id AND x.role_id=ur.role_id AND x.company_id=g.company_id);
 INSERT dbo.user_platform_roles(user_id,role_id,is_primary,valid_from,valid_until,legacy_user_role_id)
 SELECT ur.user_id,ur.role_id,ur.is_primary,ur.valid_from,ur.valid_until,ur.id
 FROM dbo.user_roles ur JOIN dbo.users u ON u.id=ur.user_id
 WHERE u.is_active=1 AND u.deleted_at IS NULL AND EXISTS(
  SELECT 1 FROM dbo.role_module_permissions p JOIN dbo.modules m ON m.id=p.module_id
  WHERE p.role_id=ur.role_id AND p.company_id IS NULL AND p.can_view=1 AND m.workspace_scope='SYSTEM' AND m.deleted_at IS NULL);

 /* Keep original global module identities and grants. Company administration uses new module identities,
    so dormant company-specific grants on old SYSTEM modules cannot suddenly become active. */
 DECLARE @parent bigint=(SELECT id FROM dbo.modules WHERE module_code='IT_SETUP' AND deleted_at IS NULL);
 IF @parent IS NULL THROW 56106,'IT Setup parent is required.',1;
 IF EXISTS(SELECT 1 FROM dbo.modules WHERE module_code IN ('COMPANY_ACCESS_RIGHT_SETUP','COMPANY_USER_ACCESS_GROUP_SETUP','COMPANY_COMPANY_ACCESS_SETUP','SYSTEM_PARAMETER_GLOBAL','SYSTEM_PARAMETER_COMPANY'))
  THROW 56107,'New module code collision; review instead of overwriting.',1;
 DECLARE @new TABLE(code varchar(100),slug varchar(100),label nvarchar(200),scope varchar(30),source_code varchar(100),supports_create bit,supports_delete bit,sort_order int);
 INSERT @new VALUES
 ('COMPANY_ACCESS_RIGHT_SETUP','access-right-setup',N'Company Access Right Setup','COMPANY','ACCESS_RIGHT_SETUP',0,0,31),
 ('COMPANY_USER_ACCESS_GROUP_SETUP','user-access-group-setup',N'Company User Access Groups','COMPANY','USER_ACCESS_GROUP_SETUP',1,1,32),
 ('COMPANY_COMPANY_ACCESS_SETUP','company-access-setup',N'Company Access Setup','COMPANY','COMPANY_ACCESS_SETUP',1,1,33),
 ('SYSTEM_PARAMETER_GLOBAL','system-parameter-global',N'Global System Parameters','SYSTEM','SYSTEM_PARAMETER_SETUP',0,0,34),
 ('SYSTEM_PARAMETER_COMPANY','system-parameter-company',N'Company System Parameters','COMPANY','SYSTEM_PARAMETER_SETUP',0,0,35);
 UPDATE dbo.modules SET route_slug='platform-access-rights',module_name=N'Platform Access Rights' WHERE module_code='ACCESS_RIGHT_SETUP';
 UPDATE dbo.modules SET route_slug='platform-memberships',module_name=N'Platform Memberships' WHERE module_code='USER_ACCESS_GROUP_SETUP';
 UPDATE dbo.modules SET is_active=0,route_slug=CASE WHEN module_code='COMPANY_ACCESS_SETUP' THEN 'legacy-company-access-setup' ELSE route_slug END
 WHERE module_code IN ('SYSTEM_PARAMETER_SETUP','COMPANY_ACCESS_SETUP');
 INSERT dbo.modules(module_code,module_name,parent_module_id,module_type,route_slug,sort_order,is_active,supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope,created_at)
 SELECT code,label,@parent,'PAGE',slug,sort_order,1,supports_create,1,supports_delete,0,0,0,0,scope,'COMPANY',SYSDATETIMEOFFSET() FROM @new;
 INSERT dbo.role_module_permissions(role_id,module_id,company_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
 SELECT p.role_id,target.id,NULL,p.can_view,0,p.can_edit,0,0,0,0
 FROM @new n JOIN dbo.modules source ON source.module_code=n.source_code
 JOIN dbo.modules target ON target.module_code=n.code JOIN dbo.role_module_permissions p ON p.module_id=source.id AND p.company_id IS NULL
 WHERE n.scope='SYSTEM';
 INSERT dbo.role_module_permissions(role_id,module_id,company_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
 SELECT DISTINCT p.role_id,target.id,ur.company_id,p.can_view,p.can_create & n.supports_create,p.can_edit,p.can_delete & n.supports_delete,0,0,0
 FROM @new n JOIN dbo.modules source ON source.module_code=n.source_code
 JOIN dbo.modules target ON target.module_code=n.code JOIN dbo.role_module_permissions p ON p.module_id=source.id AND p.company_id IS NULL
 JOIN dbo.user_company_roles ur ON ur.role_id=p.role_id WHERE n.scope='COMPANY';
 /* Preserve the historical credential-management capability as an explicit named action,
    rather than turning ordinary parameter Edit into password-setting authority. */
 INSERT dbo.module_actions(module_id,action_code,label,description,sort_order,is_active,created_at)
 SELECT id,'parameters.default-password',N'Manage default new-user password',N'Separate credential-setting capability; values remain masked and are never audited.',1,1,SYSDATETIMEOFFSET()
 FROM dbo.modules WHERE module_code='SYSTEM_PARAMETER_GLOBAL';
 INSERT dbo.role_module_action_permissions(role_id,module_action_id,company_id,is_allowed,created_at)
 SELECT p.role_id,a.id,NULL,1,SYSDATETIMEOFFSET()
 FROM dbo.role_module_permissions p JOIN dbo.modules old ON old.id=p.module_id
 JOIN dbo.roles r ON r.id=p.role_id
 CROSS JOIN dbo.module_actions a JOIN dbo.modules target ON target.id=a.module_id
 WHERE old.module_code='SYSTEM_PARAMETER_SETUP' AND p.company_id IS NULL AND p.can_view=1 AND p.can_edit=1
 AND r.role_code IN ('SYSTEM_DEVELOPER','SUPER_ADMIN') AND target.module_code='SYSTEM_PARAMETER_GLOBAL' AND a.action_code='parameters.default-password';
 /* Login administration previously depended on system-account bypass configuration.
    Replace that shortcut with a separately grantable company action. Do not guess
    assignments or automatically turn ordinary Employee List Edit into account control. */
 INSERT dbo.module_actions(module_id,action_code,label,description,sort_order,is_active,created_at)
 SELECT id,'accounts.manage',N'Manage login accounts',N'Create, enable, disable and unlock employee logins in this company; group assignment remains separately constrained.',90,1,SYSDATETIMEOFFSET()
 FROM dbo.modules m WHERE module_code='EMPLOYEE_LIST' AND deleted_at IS NULL
 AND NOT EXISTS(SELECT 1 FROM dbo.module_actions a WHERE a.module_id=m.id AND a.action_code='accounts.manage' AND a.deleted_at IS NULL);
 IF @legacy<>(SELECT * FROM dbo.user_roles ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES)
  THROW 56108,'Legacy memberships changed unexpectedly.',1;
 EXEC(N'CREATE OR ALTER TRIGGER dbo.tr_user_roles_legacy_readonly ON dbo.user_roles AFTER INSERT,UPDATE,DELETE AS
 BEGIN
  SET NOCOUNT ON;
  IF EXISTS(SELECT 1 FROM dbo.company_authorization_migrations WHERE version=1)
   THROW 56130,''Legacy memberships are preserved read-only after company authorization cutover. Use the scoped administration services.'',1;
 END;');
 INSERT dbo.company_authorization_migrations(version,applied_at,deployed_by,legacy_memberships_hash,permission_snapshot)
 VALUES(1,SYSDATETIMEOFFSET(),ORIGINAL_LOGIN(),HASHBYTES('SHA2_256',@legacy),@permissions);
 COMMIT;
 PRINT 'Scoped stores deployed. Legacy memberships, dormant grants, employee/payroll data and audit history preserved. Feature remains disabled until separately configured.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
