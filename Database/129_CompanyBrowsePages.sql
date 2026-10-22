/* Additive registration only. No grants, memberships, accounts or business data are changed.
   Execute only with explicit approval in the same connection:
   EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowsePages',@value=1; */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveCompanyBrowsePages')),0)<>1
    THROW 55900,'Explicit Company Directory/My Companies registration approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 55901,'Unexpected database. Verify the deployment target.',1;
IF OBJECT_ID('dbo.modules','U') IS NULL OR OBJECT_ID('dbo.role_module_permissions','U') IS NULL
    THROW 55902,'Existing HRMS module and permission tables are required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @before nvarchar(max)=(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
 DECLARE @memberships nvarchar(max)=(SELECT * FROM dbo.user_company_access ORDER BY user_id,company_id FOR JSON PATH,INCLUDE_NULL_VALUES);
 DECLARE @parent bigint;
 IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='SYSTEM' AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL)<>1
    THROW 55903,'A unique active System Setup parent is required.',1;
 SELECT @parent=id FROM dbo.modules WHERE module_code='SYSTEM';
 DECLARE @pages TABLE(code varchar(80),slug varchar(80),label nvarchar(100),description nvarchar(500),sort_order int);
 INSERT @pages VALUES
 ('COMPANY_DIRECTORY','company-directory',N'Company Directory',N'Explicitly granted, read-only cross-company names, codes, logos and status. Does not grant workspace or business-data access.',35),
 ('MY_COMPANIES','my-companies',N'My Companies',N'Read-only self-service list of the signed-in user''s existing company assignments. Reuses the protected company switcher.',36);
 IF EXISTS(SELECT 1 FROM @pages p WHERE (SELECT COUNT(*) FROM dbo.modules m WITH(UPDLOCK,HOLDLOCK) WHERE m.module_code=p.code OR m.route_slug=p.slug)>1)
    THROW 55904,'Duplicate company browsing module identities exist. Review manually.',1;
 IF EXISTS(SELECT 1 FROM dbo.modules m JOIN @pages p ON m.module_code=p.code OR m.route_slug=p.slug
    WHERE m.module_code<>p.code OR ISNULL(m.route_slug,'')<>p.slug OR ISNULL(m.parent_module_id,0)<>@parent
      OR m.module_type<>'PAGE' OR m.workspace_scope<>'SYSTEM' OR m.data_scope<>'ORGANIZATION' OR m.is_active<>1 OR m.deleted_at IS NOT NULL
      OR m.supports_create<>0 OR m.supports_edit<>0 OR m.supports_delete<>0 OR m.supports_approve<>0 OR m.supports_export<>0 OR m.is_sensitive<>0)
    THROW 55905,'Conflicting company browsing module registration. Existing identities will not be overwritten.',1;
 INSERT dbo.modules(module_code,module_name,parent_module_id,description,sort_order,is_active,module_type,route_slug,
    supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope,created_at)
 SELECT p.code,p.label,@parent,p.description,p.sort_order,1,'PAGE',p.slug,0,0,0,0,0,0,0,'SYSTEM','ORGANIZATION',SYSDATETIMEOFFSET()
 FROM @pages p WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=p.code);
 IF @before<>(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES)
    OR @memberships<>(SELECT * FROM dbo.user_company_access ORDER BY user_id,company_id FOR JSON PATH,INCLUDE_NULL_VALUES)
    THROW 55906,'Existing permissions or company assignments changed unexpectedly. Rolled back.',1;
 COMMIT TRANSACTION;
 PRINT 'Company browsing pages registered. No directory grants or company assignments were added.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;
