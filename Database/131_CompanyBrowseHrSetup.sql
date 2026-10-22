/* Menu placement only. Retain Company master, all grants and company assignments.
   EXEC sys.sp_set_session_context @key=N'ApproveCompanyBrowseHrSetup',@value=1; */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveCompanyBrowseHrSetup')),0)<>1
 THROW 55920,'Explicit company browsing HR Setup placement approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
 THROW 55921,'Unexpected database. Verify deployment target.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @system bigint,@hr bigint;
 IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='SYSTEM' AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL)<>1
    THROW 55922,'Unique active System Setup is required.',1;
 SELECT @system=id FROM dbo.modules WHERE module_code='SYSTEM';
 IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='HR_SETUP' AND parent_module_id=@system AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL)<>1
    THROW 55923,'Unique active HR Setup beneath System Setup is required.',1;
 SELECT @hr=id FROM dbo.modules WHERE module_code='HR_SETUP';
 IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES'))<>2
    THROW 55924,'Install company browsing registration 129 first.',1;
 IF EXISTS(SELECT 1 FROM dbo.modules WHERE module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES')
    AND (parent_module_id NOT IN (@system,@hr) OR parent_module_id IS NULL OR deleted_at IS NOT NULL OR is_active<>1
      OR module_type<>'PAGE' OR workspace_scope<>'SYSTEM' OR data_scope<>'ORGANIZATION'
      OR route_slug<>CASE module_code WHEN 'COMPANY_DIRECTORY' THEN 'company-directory' ELSE 'my-companies' END
      OR supports_create<>0 OR supports_edit<>0 OR supports_delete<>0 OR supports_approve<>0 OR supports_export<>0 OR is_sensitive<>0))
    THROW 55925,'Conflicting company browsing identity. No existing record was overwritten.',1;
 DECLARE @grants nvarchar(max)=(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
 DECLARE @assignments nvarchar(max)=(SELECT * FROM dbo.user_company_access ORDER BY user_id,company_id FOR JSON PATH,INCLUDE_NULL_VALUES);
 UPDATE dbo.modules SET parent_module_id=@hr,sort_order=CASE module_code WHEN 'MY_COMPANIES' THEN 10 ELSE 11 END,
    updated_at=SYSDATETIMEOFFSET()
 WHERE module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES')
    AND (parent_module_id<>@hr OR sort_order<>CASE module_code WHEN 'MY_COMPANIES' THEN 10 ELSE 11 END);
 IF @grants<>(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES)
    OR @assignments<>(SELECT * FROM dbo.user_company_access ORDER BY user_id,company_id FOR JSON PATH,INCLUDE_NULL_VALUES)
    THROW 55926,'Permissions or assignments changed unexpectedly. Rolled back.',1;
 COMMIT TRANSACTION;
 PRINT 'Company browsing pages moved beneath HR Setup. Existing Company module, capabilities and assignments retained.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;
