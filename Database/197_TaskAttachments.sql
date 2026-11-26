SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%' THROW 56970,'Unexpected task attachment database.',1;
IF OBJECT_ID('dbo.appraisal_tasks','U') IS NULL THROW 56971,'Install the appraisal task calendar first.',1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.task_attachment_content','U') IS NULL
    CREATE TABLE dbo.task_attachment_content (
        StorageKey uniqueidentifier NOT NULL PRIMARY KEY,
        Data varbinary(max) NOT NULL
    );
IF OBJECT_ID('dbo.task_attachments','U') IS NULL
BEGIN
    CREATE TABLE dbo.task_attachments (
        Id bigint IDENTITY PRIMARY KEY,
        TaskId bigint NOT NULL REFERENCES dbo.appraisal_tasks(Id),
        Kind nvarchar(12) NOT NULL CHECK (Kind IN ('material','submission')),
        Version int NOT NULL CHECK (Version >= 1),
        UploadedBy bigint NOT NULL REFERENCES dbo.users(id),
        OriginalName nvarchar(150) NOT NULL,
        StorageKey uniqueidentifier NOT NULL UNIQUE REFERENCES dbo.task_attachment_content(StorageKey),
        MimeType nvarchar(100) NOT NULL,
        SizeBytes bigint NOT NULL CHECK (SizeBytes > 0),
        Checksum nvarchar(64) NOT NULL,
        ScanStatus nvarchar(20) NOT NULL CHECK (ScanStatus IN ('clean','pending','blocked','failed')),
        CreatedAt datetimeoffset NOT NULL,
        DeletedAt datetimeoffset NULL,
        SupersededAt datetimeoffset NULL,
        UploadId uniqueidentifier NOT NULL,
        Position int NOT NULL
    );
    CREATE INDEX IX_TaskAttachments_Task_Kind ON dbo.task_attachments(TaskId, Kind, Version);
    CREATE UNIQUE INDEX UX_TaskAttachments_Upload ON dbo.task_attachments(TaskId, UploadedBy, UploadId, Position);
END;
COMMIT;
