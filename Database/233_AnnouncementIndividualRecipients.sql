SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.communication_audience_recipient', 'U') IS NULL
    CREATE TABLE dbo.communication_audience_recipient (
        ItemId uniqueidentifier NOT NULL,
        CompanyId bigint NOT NULL,
        UserId bigint NOT NULL,
        CONSTRAINT PK_communication_audience_recipient PRIMARY KEY (ItemId, CompanyId, UserId),
        CONSTRAINT FK_communication_audience_recipient_item
            FOREIGN KEY (ItemId) REFERENCES dbo.communication_items(Id) ON DELETE CASCADE
    );

COMMIT TRANSACTION;
