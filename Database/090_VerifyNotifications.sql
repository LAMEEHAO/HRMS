IF OBJECT_ID('dbo.notification_events','U') IS NULL OR OBJECT_ID('dbo.notification_recipients','U') IS NULL
 OR OBJECT_ID('dbo.notification_preferences','U') IS NULL OR OBJECT_ID('dbo.notification_delivery_outbox','U') IS NULL
 THROW 51000, 'Notification tables are missing.', 1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE name IN
 ('FK_notification_recipients_event','FK_notification_recipients_user','FK_notification_recipients_company',
  'FK_notification_preferences_user','FK_notification_preferences_company','FK_notification_delivery_recipient') AND is_disabled=0)<>6
 THROW 51000, 'Notification ownership/reference constraints are missing or disabled.', 1;
IF EXISTS(SELECT 1 FROM dbo.notification_recipients GROUP BY DeduplicationKey HAVING COUNT(*)>1)
 THROW 51000, 'Duplicate notification recipients detected.', 1;
IF EXISTS(
 SELECT 1 FROM (VALUES
  ('notification_events','IX_notification_events_OperationId_EntityType_EntityId',1),
  ('notification_events','IX_notification_events_Status_NextAttemptAt',0),
  ('notification_recipients','IX_notification_recipients_DeduplicationKey',1),
  ('notification_recipients','IX_notification_recipients_UserId_CompanyId_CreatedAt',0),
  ('notification_recipients','IX_notification_recipients_OpenActions',0),
  ('notification_preferences','IX_notification_preferences_UserId_CompanyId_Category',1),
  ('notification_delivery_outbox','IX_notification_delivery_outbox_RecipientId_Channel',1),
  ('notification_delivery_outbox','IX_notification_delivery_outbox_Status_NextAttemptAt',0)
 ) expected(TableName,IndexName,IsUnique)
 LEFT JOIN sys.indexes i ON i.object_id=OBJECT_ID('dbo.'+expected.TableName) AND i.name=expected.IndexName
 WHERE i.index_id IS NULL OR i.is_unique<>expected.IsUnique OR i.is_disabled=1)
 THROW 51000, 'Notification deduplication/dispatch indexes are missing or disabled.', 1;
PRINT 'Notification tables and ownership constraints verified; no business records changed.';
