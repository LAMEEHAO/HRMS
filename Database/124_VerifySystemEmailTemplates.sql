/* Read-only deployment verification. */
SET NOCOUNT ON;
IF (SELECT COUNT(*) FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES' AND route_slug='email-templates' AND is_active=1 AND deleted_at IS NULL
    AND supports_edit=1 AND supports_approve=1 AND supports_create=0 AND supports_delete=0 AND supports_export=0 AND workspace_scope='SYSTEM' AND data_scope='ORGANIZATION')<>1
 THROW 55720,'Email Template module is missing or has unexpected capabilities.',1;
IF OBJECT_ID('dbo.system_email_templates','U') IS NULL OR OBJECT_ID('dbo.system_email_template_versions','U') IS NULL
 THROW 55721,'Email Template tables are missing.',1;
IF (SELECT COUNT(*) FROM sys.triggers WHERE name IN('TR_system_email_version_immutable','TR_system_email_template_no_delete','TR_system_email_template_owner') AND is_disabled=0)<>3
 THROW 55722,'Email Template integrity/immutability triggers are missing or disabled.',1;
IF EXISTS(SELECT 1 FROM sys.foreign_keys WHERE (parent_object_id IN(OBJECT_ID('dbo.system_email_templates'),OBJECT_ID('dbo.system_email_template_versions')) OR referenced_object_id=OBJECT_ID('dbo.system_email_template_versions')) AND (is_disabled=1 OR is_not_trusted=1 OR delete_referential_action<>0))
 THROW 55723,'Email Template foreign keys must be enabled, trusted and non-cascading.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.system_email_templates'),OBJECT_ID('dbo.system_email_template_versions')) OR referenced_object_id=OBJECT_ID('dbo.system_email_template_versions'))<>6
 THROW 55726,'Expected six template/history/notification foreign keys.',1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE name IN('CK_email_template_content','CK_notification_email_template_pin') AND is_disabled=0 AND is_not_trusted=0)<>2
 THROW 55727,'Email Template content/pinning integrity checks are missing or disabled.',1;
IF COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateKey') IS NULL OR COL_LENGTH('dbo.notification_delivery_outbox','EmailTemplateVersionId') IS NULL
 THROW 55724,'Notification email version pinning columns are missing.',1;
IF EXISTS(SELECT 1 FROM dbo.system_email_templates h LEFT JOIN dbo.system_email_template_versions d ON d.id=h.draft_version_id LEFT JOIN dbo.system_email_template_versions p ON p.id=h.published_version_id
 WHERE (h.draft_version_id IS NOT NULL AND (d.id IS NULL OR d.template_id<>h.id)) OR (h.published_version_id IS NOT NULL AND (p.id IS NULL OR p.template_id<>h.id)))
 THROW 55725,'A revision pointer belongs to the wrong template.',1;
SELECT module_code,module_name,route_slug,workspace_scope,data_scope FROM dbo.modules WHERE module_code='EMAIL_TEMPLATES';
SELECT COUNT_BIG(*) AS template_count,(SELECT COUNT_BIG(*) FROM dbo.system_email_template_versions) AS revision_count FROM dbo.system_email_templates;
