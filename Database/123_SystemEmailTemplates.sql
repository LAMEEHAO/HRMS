/* Manual, additive deployment. In the SAME user-approved connection:
   EXEC sys.sp_set_session_context @key=N'ApproveSystemEmailTemplates',@value=1;
   No business records, accounts, roles, grants, existing emails or audit history are rewritten.
   No templates are published and no messages are queued by this script. */
SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_NULLS ON; SET QUOTED_IDENTIFIER ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveSystemEmailTemplates')),0)<>1
    THROW 55700,'Explicit System Email Templates deployment approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 55701,'Unexpected database. Verify the deployment target.',1;
IF OBJECT_ID('dbo.notification_delivery_outbox','U') IS NULL OR OBJECT_ID('dbo.email_outbox','U') IS NULL
    THROW 55702,'Existing notification and recruitment outboxes are required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @grants nvarchar(max)=(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
 DECLARE @parent bigint;
 IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='SYSTEM' AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL)<>1
    THROW 55703,'An active unique System Setup parent is required.',1;
 SELECT @parent=id FROM dbo.modules WHERE module_code='SYSTEM';
 IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='EMAIL_TEMPLATES' OR route_slug='email-templates')>1
    THROW 55704,'Duplicate email template module identities exist.',1;
 IF EXISTS(SELECT 1 FROM dbo.modules WHERE (module_code='EMAIL_TEMPLATES' OR route_slug='email-templates') AND
    (module_code<>'EMAIL_TEMPLATES' OR ISNULL(route_slug,'')<>'email-templates' OR ISNULL(parent_module_id,0)<>@parent OR module_type<>'PAGE' OR is_active<>1 OR deleted_at IS NOT NULL OR
     supports_create<>0 OR supports_edit<>1 OR supports_approve<>1 OR supports_delete<>0 OR supports_export<>0 OR workspace_scope<>'SYSTEM' OR data_scope<>'ORGANIZATION'))
    THROW 55705,'Conflicting email template registration. Review manually; existing identities will not be overwritten.',1;
 IF OBJECT_ID('dbo.system_email_templates','U') IS NULL
    CREATE TABLE dbo.system_email_templates(
      id bigint IDENTITY PRIMARY KEY,code nvarchar(80) NOT NULL,
      draft_version_id bigint NULL,published_version_id bigint NULL,
      updated_at datetimeoffset NOT NULL,updated_by bigint NOT NULL REFERENCES dbo.users(id),row_version rowversion NOT NULL,
      CONSTRAINT UX_system_email_template_code UNIQUE(code));
 IF OBJECT_ID('dbo.system_email_template_versions','U') IS NULL
    CREATE TABLE dbo.system_email_template_versions(
      id bigint IDENTITY PRIMARY KEY,template_id bigint NOT NULL REFERENCES dbo.system_email_templates(id),version_no int NOT NULL,
      subject nvarchar(250) NOT NULL,body nvarchar(max) NOT NULL,uses_default bit NOT NULL,
      created_at datetimeoffset NOT NULL,created_by bigint NOT NULL REFERENCES dbo.users(id),
      CONSTRAINT UX_system_email_template_revision UNIQUE(template_id,version_no),
      CONSTRAINT CK_email_template_content CHECK(version_no>0 AND LEN(subject)>0 AND LEN(body)>0 AND DATALENGTH(body)<=40000));
 IF COL_LENGTH('dbo.system_email_templates','row_version') IS NULL OR COL_LENGTH('dbo.system_email_template_versions','uses_default') IS NULL
    THROW 55706,'Existing email template schema is incomplete. Review manually.',1;
 IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.system_email_templates') AND referenced_object_id=OBJECT_ID('dbo.system_email_template_versions') AND name='FK_email_template_draft')
    AND NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns k JOIN sys.columns c ON c.object_id=k.parent_object_id AND c.column_id=k.parent_column_id WHERE k.parent_object_id=OBJECT_ID('dbo.system_email_templates') AND c.name='draft_version_id')
    ALTER TABLE dbo.system_email_templates ADD CONSTRAINT FK_email_template_draft FOREIGN KEY(draft_version_id) REFERENCES dbo.system_email_template_versions(id);
 IF NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns k JOIN sys.columns c ON c.object_id=k.parent_object_id AND c.column_id=k.parent_column_id WHERE k.parent_object_id=OBJECT_ID('dbo.system_email_templates') AND c.name='published_version_id')
    ALTER TABLE dbo.system_email_templates ADD CONSTRAINT FK_email_template_published FOREIGN KEY(published_version_id) REFERENCES dbo.system_email_template_versions(id);
 IF NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.system_email_template_versions') AND name='CK_email_template_content')
    ALTER TABLE dbo.system_email_template_versions ADD CONSTRAINT CK_email_template_content CHECK(version_no>0 AND LEN(subject)>0 AND LEN(body)>0 AND DATALENGTH(body)<=40000);
 IF COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateKey') IS NULL
    ALTER TABLE dbo.notification_delivery_outbox ADD EmailTemplateKey nvarchar(80) NULL;
 IF COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateVersionId') IS NULL
    ALTER TABLE dbo.notification_delivery_outbox ADD EmailTemplateVersionId bigint NULL;
 IF NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns k JOIN sys.columns c ON c.object_id=k.parent_object_id AND c.column_id=k.parent_column_id WHERE k.parent_object_id=OBJECT_ID('dbo.notification_delivery_outbox') AND c.name='EmailTemplateVersionId')
    EXEC(N'ALTER TABLE dbo.notification_delivery_outbox ADD CONSTRAINT FK_notification_email_template_version FOREIGN KEY(EmailTemplateVersionId) REFERENCES dbo.system_email_template_versions(id);');
 IF NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.notification_delivery_outbox') AND name='CK_notification_email_template_pin')
    EXEC(N'ALTER TABLE dbo.notification_delivery_outbox ADD CONSTRAINT CK_notification_email_template_pin CHECK((EmailTemplateKey IS NULL AND EmailTemplateVersionId IS NULL) OR (EmailTemplateKey IS NOT NULL AND EmailTemplateKey LIKE ''NOTIFICATION[_]%''));');
 IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.notification_delivery_outbox') AND name='IX_notification_delivery_outbox_EmailTemplateVersionId')
    EXEC(N'CREATE INDEX IX_notification_delivery_outbox_EmailTemplateVersionId ON dbo.notification_delivery_outbox(EmailTemplateVersionId);');
 EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_system_email_version_immutable ON dbo.system_email_template_versions AFTER UPDATE,DELETE AS
 BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM deleted) THROW 55710,''Email template revisions are immutable. Create a new draft.'',1; END;');
 EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_system_email_template_no_delete ON dbo.system_email_templates AFTER DELETE AS
 BEGIN SET NOCOUNT ON; IF EXISTS(SELECT 1 FROM deleted) THROW 55711,''Email template identities cannot be deleted.'',1; END;');
 EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_system_email_template_owner ON dbo.system_email_templates AFTER INSERT,UPDATE AS
 BEGIN SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM inserted i LEFT JOIN dbo.system_email_template_versions d ON d.id=i.draft_version_id LEFT JOIN dbo.system_email_template_versions p ON p.id=i.published_version_id
 WHERE (i.draft_version_id IS NOT NULL AND (d.id IS NULL OR d.template_id<>i.id)) OR (i.published_version_id IS NOT NULL AND (p.id IS NULL OR p.template_id<>i.id)))
 THROW 55712,''Template revision must belong to the same template.'',1;
 IF EXISTS(SELECT 1 FROM inserted i JOIN deleted d ON d.id=i.id WHERE i.code<>d.code) THROW 55713,''Template code cannot be changed.'',1; END;');
 IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES')
    INSERT dbo.modules(module_code,module_name,parent_module_id,description,sort_order,is_active,module_type,route_slug,icon_key,
      supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope,created_at)
    VALUES('EMAIL_TEMPLATES',N'Email Templates',@parent,N'System-wide outgoing email wording, preview, controlled publishing and immutable revisions.',850,1,'PAGE','email-templates',NULL,
      0,1,0,1,0,0,0,'SYSTEM','ORGANIZATION',SYSDATETIMEOFFSET());
 IF @grants<>(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES)
    THROW 55707,'Existing grants changed unexpectedly. Rolled back.',1;
 COMMIT TRANSACTION;
 PRINT 'Email Template schema/menu installed. No ordinary-user grants, publications or test emails were added.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION; THROW;
END CATCH;
