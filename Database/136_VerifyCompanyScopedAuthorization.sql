/* Read-only verification. Does not enable CompanyAuthorization. */
SET NOCOUNT ON;
IF OBJECT_ID('dbo.user_company_roles','U') IS NULL OR OBJECT_ID('dbo.user_platform_roles','U') IS NULL
 THROW 56120,'Scoped membership stores are missing.',1;
IF NOT EXISTS(SELECT 1 FROM dbo.company_authorization_migrations WHERE version=1)
 THROW 56121,'Migration completion marker is missing.',1;
IF EXISTS(SELECT 1 FROM dbo.user_company_roles WHERE company_id IS NULL)
 THROW 56122,'Company membership has no company.',1;
IF EXISTS(SELECT 1 FROM dbo.user_company_roles WHERE valid_until<valid_from)
 THROW 56123,'Company membership dates are invalid.',1;
IF NOT EXISTS(SELECT 1 FROM sys.triggers WHERE name='tr_user_roles_legacy_readonly' AND is_disabled=0)
 THROW 56124,'Legacy membership write protection is missing.',1;
DECLARE @legacy nvarchar(max)=(SELECT * FROM dbo.user_roles ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
IF NOT EXISTS(SELECT 1 FROM dbo.company_authorization_migrations WHERE version=1 AND legacy_memberships_hash=HASHBYTES('SHA2_256',@legacy))
 THROW 56125,'Legacy memberships differ from the deployment snapshot.',1;
SELECT 'COMPANY_MEMBERSHIPS' AS verification,COUNT_BIG(*) AS records FROM dbo.user_company_roles
UNION ALL SELECT 'PLATFORM_MEMBERSHIPS',COUNT_BIG(*) FROM dbo.user_platform_roles
UNION ALL SELECT 'LEGACY_MEMBERSHIPS_PRESERVED',COUNT_BIG(*) FROM dbo.user_roles;
SELECT ur.id AS legacy_assignment_id,ur.user_id,ur.role_id,'Preserved legacy-only; no guessed company' AS disposition
FROM dbo.user_roles ur WHERE NOT EXISTS(SELECT 1 FROM dbo.user_company_roles c WHERE c.legacy_user_role_id=ur.id);
SELECT module_code,route_slug,workspace_scope,is_active FROM dbo.modules
WHERE module_code IN ('ACCESS_RIGHT_SETUP','USER_ACCESS_GROUP_SETUP','COMPANY_ACCESS_RIGHT_SETUP','COMPANY_USER_ACCESS_GROUP_SETUP','COMPANY_COMPANY_ACCESS_SETUP','SYSTEM_PARAMETER_GLOBAL','SYSTEM_PARAMETER_COMPANY','SYSTEM_PARAMETER_SETUP');
