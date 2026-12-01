SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.communication_audience_department', 'U') IS NULL
    CREATE TABLE dbo.communication_audience_department (
        ItemId uniqueidentifier NOT NULL,
        CompanyId bigint NOT NULL,
        DepartmentId bigint NOT NULL,
        PRIMARY KEY (ItemId, CompanyId, DepartmentId),
        FOREIGN KEY (ItemId, CompanyId) REFERENCES dbo.communication_audience(ItemId, CompanyId) ON DELETE CASCADE
    );

IF COL_LENGTH('dbo.communication_read', 'AcknowledgedAt') IS NULL
    ALTER TABLE dbo.communication_read ADD AcknowledgedAt datetimeoffset NULL;

COMMIT TRANSACTION;
