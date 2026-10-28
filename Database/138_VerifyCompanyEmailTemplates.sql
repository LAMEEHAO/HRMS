/* Read only. Run after 137 in the approved target connection. */
SET NOCOUNT ON;
IF OBJECT_ID('dbo.email_template_scope_migrations','U') IS NULL OR COL_LENGTH('dbo.system_email_templates','company_id') IS NULL
 THROW 56220,'Company email template migration is missing.',1;
IF NOT EXISTS(SELECT 1 FROM dbo.email_template_scope_migrations WHERE version=1)
 THROW 56221,'Company email template migration is incomplete.',1;
IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.system_email_templates') AND name IN('IX_system_email_templates_code','IX_system_email_templates_company_id_code') AND is_unique=1 AND has_filter=1)<>2
 THROW 56222,'Filtered unique template indexes are missing.',1;
IF COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateDefaultSubject') IS NULL OR COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateDefaultBody') IS NULL
 THROW 56223,'Notification default snapshots are missing.',1;
IF NOT EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.system_email_templates') AND name='FK_system_email_templates_company' AND delete_referential_action=0)
 THROW 56224,'Non-cascading company foreign key is missing.',1;
IF NOT EXISTS(SELECT 1 FROM sys.triggers WHERE name='TR_system_email_version_immutable' AND is_disabled=0)
 OR NOT EXISTS(SELECT 1 FROM sys.triggers WHERE name='TR_system_email_template_no_delete' AND is_disabled=0)
 OR NOT EXISTS(SELECT 1 FROM sys.triggers WHERE name='TR_system_email_template_owner' AND is_disabled=0 AND OBJECT_DEFINITION(object_id) LIKE '%company_id%')
 THROW 56225,'Template history and ownership protections are missing.',1;
IF (SELECT COUNT(*) FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES' AND route_slug='email-templates' AND workspace_scope='SYSTEM' AND module_name=N'Global Email Templates')<>1
 THROW 56226,'Original global module identity was not preserved.',1;
IF (SELECT COUNT(*) FROM dbo.modules m JOIN dbo.modules p ON p.id=m.parent_module_id WHERE m.module_code='EMAIL_TEMPLATES_COMPANY' AND m.route_slug='company-email-templates' AND m.workspace_scope='COMPANY' AND p.module_code='IT_SETUP')<>1
 THROW 56227,'Company module registration is invalid.',1;
IF EXISTS(SELECT 1 FROM dbo.role_module_permissions p JOIN dbo.modules m ON m.id=p.module_id WHERE m.module_code='EMAIL_TEMPLATES_COMPANY' AND (p.company_id IS NULL OR p.can_create<>0 OR p.can_delete<>0 OR p.can_export<>0))
 THROW 56228,'Company email grants have an invalid scope or unsupported capability.',1;
PRINT 'Company email templates verified.';
