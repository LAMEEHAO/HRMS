-- Additive/repeatable. Roll back feature activation by setting Notifications:Enabled=false;
-- retain these tables and their audit/delivery history. Never drop business data.
SET XACT_ABORT ON;
IF OBJECT_ID('dbo.notification_events','U') IS NULL
BEGIN
 CREATE TABLE dbo.notification_events (
  Id bigint IDENTITY PRIMARY KEY, OperationId uniqueidentifier NOT NULL,
  EntityType nvarchar(40) NOT NULL, EntityId bigint NOT NULL, State nvarchar(100) NOT NULL,
  CreatedAt datetimeoffset NOT NULL, Status nvarchar(20) NOT NULL, Attempts int NOT NULL,
  NextAttemptAt datetimeoffset NOT NULL, LeaseId uniqueidentifier NULL,
  LeaseUntil datetimeoffset NULL, ErrorCode nvarchar(60) NULL);
 CREATE UNIQUE INDEX IX_notification_events_OperationId_EntityType_EntityId ON dbo.notification_events(OperationId,EntityType,EntityId);
 CREATE INDEX IX_notification_events_Status_NextAttemptAt ON dbo.notification_events(Status,NextAttemptAt);
END;
IF OBJECT_ID('dbo.notification_recipients','U') IS NULL
BEGIN
 CREATE TABLE dbo.notification_recipients (
  Id bigint IDENTITY PRIMARY KEY, EventId bigint NOT NULL, UserId bigint NOT NULL, CompanyId bigint NOT NULL,
  DeduplicationKey nvarchar(200) NOT NULL, Category nvarchar(30) NOT NULL, Kind nvarchar(30) NOT NULL,
  Title nvarchar(160) NOT NULL, Summary nvarchar(300) NOT NULL, ModuleSlug nvarchar(80) NOT NULL,
  EntityType nvarchar(40) NOT NULL, EntityId bigint NOT NULL, State nvarchar(100) NOT NULL,
  RequiresAction bit NOT NULL, InAppVisible bit NOT NULL, CreatedAt datetimeoffset NOT NULL,
  ReadAt datetimeoffset NULL, ResolvedAt datetimeoffset NULL, DueAt datetimeoffset NULL,
  LastReminderAt datetimeoffset NULL, ReminderCount int NOT NULL,
  CONSTRAINT FK_notification_recipients_event FOREIGN KEY(EventId) REFERENCES dbo.notification_events(Id),
  CONSTRAINT FK_notification_recipients_user FOREIGN KEY(UserId) REFERENCES dbo.users(id),
  CONSTRAINT FK_notification_recipients_company FOREIGN KEY(CompanyId) REFERENCES dbo.companies(id));
 CREATE UNIQUE INDEX IX_notification_recipients_DeduplicationKey ON dbo.notification_recipients(DeduplicationKey);
 CREATE INDEX IX_notification_recipients_UserId_CompanyId_CreatedAt ON dbo.notification_recipients(UserId,CompanyId,CreatedAt);
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.notification_recipients')
                 AND name = N'IX_notification_recipients_OpenActions')
 CREATE INDEX IX_notification_recipients_OpenActions
 ON dbo.notification_recipients(Id) INCLUDE (ResolvedAt)
 WHERE RequiresAction = 1 AND ResolvedAt IS NULL;

IF OBJECT_ID('dbo.notification_preferences','U') IS NULL
BEGIN
 CREATE TABLE dbo.notification_preferences (
  Id bigint IDENTITY PRIMARY KEY, UserId bigint NOT NULL, CompanyId bigint NOT NULL,
  Category nvarchar(30) NOT NULL, InAppEnabled bit NOT NULL, EmailEnabled bit NOT NULL, RemindersEnabled bit NOT NULL,
  CONSTRAINT FK_notification_preferences_user FOREIGN KEY(UserId) REFERENCES dbo.users(id),
  CONSTRAINT FK_notification_preferences_company FOREIGN KEY(CompanyId) REFERENCES dbo.companies(id));
 CREATE UNIQUE INDEX IX_notification_preferences_UserId_CompanyId_Category ON dbo.notification_preferences(UserId,CompanyId,Category);
END;
IF OBJECT_ID('dbo.notification_delivery_outbox','U') IS NULL
BEGIN
 CREATE TABLE dbo.notification_delivery_outbox (
  Id bigint IDENTITY PRIMARY KEY, RecipientId bigint NOT NULL, Channel nvarchar(20) NOT NULL,
  Status nvarchar(20) NOT NULL, Attempts int NOT NULL, NextAttemptAt datetimeoffset NOT NULL,
  LeaseId uniqueidentifier NULL, LeaseUntil datetimeoffset NULL,
  DeliveredAt datetimeoffset NULL, ErrorCode nvarchar(60) NULL,
  CONSTRAINT FK_notification_delivery_recipient FOREIGN KEY(RecipientId) REFERENCES dbo.notification_recipients(Id));
 CREATE UNIQUE INDEX IX_notification_delivery_outbox_RecipientId_Channel ON dbo.notification_delivery_outbox(RecipientId,Channel);
 CREATE INDEX IX_notification_delivery_outbox_Status_NextAttemptAt ON dbo.notification_delivery_outbox(Status,NextAttemptAt);
END;
