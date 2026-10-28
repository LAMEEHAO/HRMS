/* Manual approved deployment, after 135/136. Back up HRMS and stop old app/workers first.
   In this same connection:
   EXEC sys.sp_set_session_context @key=N'ApproveCompanyEmailTemplates',@value=1;
   Existing global content, versions, accounts, memberships and grants are preserved. */
SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveCompanyEmailTemplates')),0)<>1
 THROW 56201,'Explicit company email templates deployment approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
 THROW 56202,'Unexpected database; verify deployment target.',1;
IF OBJECT_ID('dbo.system_email_templates','U') IS NULL OR OBJECT_ID('dbo.user_company_roles','U') IS NULL
 THROW 56203,'Email templates and company authorization migrations are required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @lock int;
 EXEC @lock=sys.sp_getapplock @Resource=N'HRMS:CompanyEmailTemplates',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=15000;
 IF @lock<0 THROW 56204,'Email template deployment is busy.',1;
 IF OBJECT_ID('dbo.email_template_scope_migrations','U') IS NULL
  CREATE TABLE dbo.email_template_scope_migrations(version int NOT NULL PRIMARY KEY,applied_at datetimeoffset NOT NULL,deployed_by nvarchar(128) NOT NULL);
 IF EXISTS(SELECT 1 FROM dbo.email_template_scope_migrations WHERE version=1)
 BEGIN COMMIT; PRINT 'Company email templates already installed; rights not reseeded.'; RETURN; END;
 DECLARE @parent bigint=(SELECT id FROM dbo.modules WHERE module_code='IT_SETUP' AND deleted_at IS NULL AND is_active=1);
 DECLARE @source bigint=(SELECT id FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES' AND workspace_scope='SYSTEM' AND route_slug='email-templates');
 IF @parent IS NULL OR @source IS NULL THROW 56205,'Active IT Setup and the original global email module are required.',1;
 IF EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES_COMPANY' OR route_slug='company-email-templates')
  THROW 56206,'Company email module collision; review rather than overwrite.',1;
 IF COL_LENGTH('dbo.system_email_templates','company_id') IS NULL
  ALTER TABLE dbo.system_email_templates ADD company_id bigint NULL;
 IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE name='FK_system_email_templates_company')
  EXEC(N'ALTER TABLE dbo.system_email_templates ADD CONSTRAINT FK_system_email_templates_company FOREIGN KEY(company_id) REFERENCES dbo.companies(id);');
 /* 123 created a UNIQUE constraint, not a standalone index. Support EF-created rehearsal schemas too. */
 DECLARE @drop nvarchar(max)=N'';
 SELECT @drop+=CASE WHEN i.is_unique_constraint=1 THEN N'ALTER TABLE dbo.system_email_templates DROP CONSTRAINT '+QUOTENAME(i.name)+N';'
   ELSE N'DROP INDEX '+QUOTENAME(i.name)+N' ON dbo.system_email_templates;' END
 FROM sys.indexes i WHERE i.object_id=OBJECT_ID('dbo.system_email_templates') AND i.is_unique=1 AND i.is_primary_key=0 AND i.has_filter=0
 AND (SELECT COUNT(*) FROM sys.index_columns ic WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal>0)=1
 AND EXISTS(SELECT 1 FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
  WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.key_ordinal=1 AND c.name='code');
 EXEC sys.sp_executesql @drop;
 IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.system_email_templates') AND name='IX_system_email_templates_code')
  EXEC(N'CREATE UNIQUE INDEX IX_system_email_templates_code ON dbo.system_email_templates(code) WHERE company_id IS NULL;');
 IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.system_email_templates') AND name='IX_system_email_templates_company_id_code')
  EXEC(N'CREATE UNIQUE INDEX IX_system_email_templates_company_id_code ON dbo.system_email_templates(company_id,code) WHERE company_id IS NOT NULL;');
 IF COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateDefaultSubject') IS NULL
  ALTER TABLE dbo.notification_delivery_outbox ADD EmailTemplateDefaultSubject nvarchar(250) NULL;
 IF COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateDefaultBody') IS NULL
  ALTER TABLE dbo.notification_delivery_outbox ADD EmailTemplateDefaultBody nvarchar(max) NULL;
 EXEC(N'ALTER TABLE dbo.notification_delivery_outbox ADD CONSTRAINT CK_notification_template_default_snapshot CHECK
  ((EmailTemplateDefaultSubject IS NULL AND EmailTemplateDefaultBody IS NULL) OR
   (EmailTemplateDefaultSubject IS NOT NULL AND EmailTemplateDefaultBody IS NOT NULL AND DATALENGTH(EmailTemplateDefaultBody)<=40000 AND EmailTemplateKey IS NOT NULL AND EmailTemplateVersionId IS NULL));');
 EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_system_email_template_owner ON dbo.system_email_templates AFTER INSERT,UPDATE AS
 BEGIN SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM inserted i LEFT JOIN dbo.system_email_template_versions d ON d.id=i.draft_version_id LEFT JOIN dbo.system_email_template_versions p ON p.id=i.published_version_id
 WHERE (i.draft_version_id IS NOT NULL AND (d.id IS NULL OR d.template_id<>i.id)) OR (i.published_version_id IS NOT NULL AND (p.id IS NULL OR p.template_id<>i.id)))
 THROW 55712,''Template revision must belong to the same template.'',1;
 IF EXISTS(SELECT 1 FROM inserted i JOIN deleted d ON d.id=i.id WHERE i.code<>d.code OR ISNULL(i.company_id,-1)<>ISNULL(d.company_id,-1))
 THROW 56207,''Template code and company cannot be changed.'',1; END;');
 UPDATE dbo.modules SET module_name=N'Global Email Templates' WHERE id=@source;
 INSERT dbo.modules(module_code,module_name,parent_module_id,module_type,route_slug,sort_order,is_active,supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope,created_at)
 VALUES('EMAIL_TEMPLATES_COMPANY',N'Company Email Templates',@parent,'PAGE','company-email-templates',36,1,0,1,0,1,0,0,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET());
 DECLARE @target bigint=(SELECT id FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES_COMPANY');
 INSERT dbo.role_module_permissions(role_id,module_id,company_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
 SELECT DISTINCT p.role_id,@target,ur.company_id,p.can_view,0,p.can_edit,0,p.can_approve,0,0
 FROM dbo.role_module_permissions p JOIN dbo.user_company_roles ur ON ur.role_id=p.role_id
 JOIN dbo.users u ON u.id=ur.user_id JOIN dbo.roles r ON r.id=ur.role_id JOIN dbo.companies c ON c.id=ur.company_id
 WHERE p.module_id=@source AND p.company_id IS NULL AND p.can_view=1
 AND ur.valid_from<=CONVERT(date,SYSDATETIMEOFFSET()) AND (ur.valid_until IS NULL OR ur.valid_until>=CONVERT(date,SYSDATETIMEOFFSET()))
 AND u.is_active=1 AND u.deleted_at IS NULL AND u.locked_at IS NULL AND r.is_active=1 AND r.deleted_at IS NULL AND c.is_active=1 AND c.deleted_at IS NULL;
 INSERT dbo.email_template_scope_migrations VALUES(1,SYSDATETIMEOFFSET(),ORIGINAL_LOGIN());
 COMMIT;
 PRINT 'Company email template schema/menu installed. No company overrides or emails created.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK; THROW;
END CATCH;
