SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.communication_items', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.communication_items (
        Id uniqueidentifier NOT NULL PRIMARY KEY, CompanyId bigint NOT NULL REFERENCES dbo.companies(id),
        Kind nvarchar(16) NOT NULL, Phase nvarchar(16) NOT NULL, Title nvarchar(180) NOT NULL,
        Message nvarchar(max) NOT NULL, Category nvarchar(16) NOT NULL, Reference nvarchar(80),
        EffectiveDate date, CircularId uniqueidentifier REFERENCES dbo.communication_items(Id),
        CreatedAt datetimeoffset NOT NULL, UpdatedAt datetimeoffset, StartsAt datetimeoffset, EndsAt datetimeoffset, PublishedAt datetimeoffset,
        Version rowversion
    );
    CREATE INDEX IX_communication_items_CompanyId_Kind_Phase ON dbo.communication_items(CompanyId, Kind, Phase);
    CREATE TABLE dbo.communication_audience (
        ItemId uniqueidentifier NOT NULL REFERENCES dbo.communication_items(Id),
        CompanyId bigint NOT NULL REFERENCES dbo.companies(id), PRIMARY KEY(ItemId, CompanyId)
    );
    CREATE INDEX IX_communication_audience_CompanyId ON dbo.communication_audience(CompanyId);
    CREATE TABLE dbo.communication_file (
        Id uniqueidentifier NOT NULL PRIMARY KEY, ItemId uniqueidentifier NOT NULL REFERENCES dbo.communication_items(Id),
        Name nvarchar(180) NOT NULL, Main bit NOT NULL, Size int NOT NULL, Content varbinary(max) NOT NULL
    );
    CREATE INDEX IX_communication_file_ItemId ON dbo.communication_file(ItemId);
    CREATE TABLE dbo.communication_read (
        ItemId uniqueidentifier NOT NULL REFERENCES dbo.communication_items(Id), UserId bigint NOT NULL REFERENCES dbo.users(id),
        Dismissed bit NOT NULL, PRIMARY KEY(ItemId, UserId)
    );
    CREATE TABLE dbo.communication_history (
        Id uniqueidentifier NOT NULL PRIMARY KEY, ItemId uniqueidentifier NOT NULL REFERENCES dbo.communication_items(Id),
        UserId bigint NOT NULL, Action nvarchar(60) NOT NULL, At datetimeoffset NOT NULL, Count int
    );
    CREATE INDEX IX_communication_history_ItemId_At ON dbo.communication_history(ItemId, At);
    CREATE TABLE dbo.communication_templates (
        Id uniqueidentifier NOT NULL PRIMARY KEY, Name nvarchar(100) NOT NULL, Title nvarchar(180) NOT NULL,
        Message nvarchar(max) NOT NULL, Category nvarchar(16) NOT NULL, Disabled bit NOT NULL
    );
    INSERT dbo.communication_templates VALUES
        (NEWID(), N'General update', N'', N'', N'Info', 0),
        (NEWID(), N'Important reminder', N'', N'', N'Important', 0),
        (NEWID(), N'Urgent notice', N'', N'', N'Urgent', 0);
    CREATE TABLE dbo.communication_delivery (
        Id uniqueidentifier NOT NULL PRIMARY KEY, ItemId uniqueidentifier NOT NULL REFERENCES dbo.communication_items(Id),
        UserId bigint NOT NULL, CompanyId bigint NOT NULL, Address nvarchar(320) NOT NULL,
        Link nvarchar(500) NOT NULL, State nvarchar(16) NOT NULL, AttemptedAt datetimeoffset,
        UNIQUE(ItemId, UserId)
    );
    CREATE INDEX IX_communication_delivery_State ON dbo.communication_delivery(State);
END;

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'COMMUNICATIONS')
BEGIN
    INSERT dbo.modules (module_code,module_name,module_type,sort_order,is_active,is_system,icon_key,
        supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,
        workspace_scope,data_scope,created_at)
    VALUES ('COMMUNICATIONS',N'Communications','GROUP',180,1,1,'communications-bell',0,0,0,0,0,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET());
    DECLARE @groupId bigint = (SELECT id FROM dbo.modules WHERE module_code='COMMUNICATIONS');
    INSERT dbo.modules (module_code,module_name,parent_module_id,route_slug,module_type,sort_order,is_active,is_system,icon_key,
        supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,
        workspace_scope,data_scope,created_at)
    VALUES ('ANNOUNCEMENTS',N'Announcements',@groupId,'announcements','PAGE',1,1,1,'communications-bell',1,1,1,1,0,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET()),
        ('CIRCULARS',N'Circulars',@groupId,'circulars','PAGE',2,1,1,'communications-file',1,1,1,1,0,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET());

    INSERT dbo.role_module_permissions (company_id,role_id,module_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
    SELECT DISTINCT grant_row.company_id, grant_row.role_id, target.id, 1,0,0,0,0,0,0
    FROM dbo.role_module_permissions grant_row
    JOIN dbo.modules source ON source.id=grant_row.module_id AND source.workspace_scope='COMPANY'
    CROSS JOIN dbo.modules target
    WHERE grant_row.can_view=1 AND grant_row.company_id IS NOT NULL
        AND target.module_code IN ('COMMUNICATIONS','ANNOUNCEMENTS','CIRCULARS');
END;
COMMIT TRANSACTION;
