SET NOCOUNT ON;

SET XACT_ABORT ON;

SET ANSI_NULLS ON;

SET ANSI_PADDING ON;

SET ANSI_WARNINGS ON;

SET ARITHABORT ON;

SET CONCAT_NULL_YIELDS_NULL ON;

SET QUOTED_IDENTIFIER ON;


GO
/* ---------- document numbers: add DO and GRN ---------- */
CREATE OR ALTER PROCEDURE dbo.usp_Acc_NextDocumentNumber
@CompanyId BIGINT, @DocType VARCHAR (10), @DocDate DATE, @DocNo NVARCHAR (40) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @prefix AS VARCHAR (10) = CASE @DocType WHEN 'RFQ' THEN 'RFQ' WHEN 'SQ' THEN 'SQ' WHEN 'PO' THEN 'PO' WHEN 'VBILL' THEN 'BILL' WHEN 'SQUOTE' THEN 'QT' WHEN 'SORDER' THEN 'SO' WHEN 'SINV' THEN 'INV' WHEN 'DO' THEN 'DO' WHEN 'GRN' THEN 'GRN' ELSE NULL END;
    IF @prefix IS NULL
        THROW 55310, 'Unsupported accounting document type.', 1;
    DECLARE @year AS SMALLINT = YEAR(@DocDate);
    DECLARE @next AS INT;
    BEGIN TRANSACTION;
    UPDATE dbo.AccDocumentCounters WITH (UPDLOCK, HOLDLOCK)
    SET    @next = LastValue = LastValue + 1
    WHERE  CompanyId = @CompanyId
           AND DocType = @DocType
           AND CounterYear = @year;
    IF @@ROWCOUNT = 0
        BEGIN
            SET @next = 1;
            INSERT  dbo.AccDocumentCounters (
                CompanyId,
                DocType,
                CounterYear,
                LastValue
            )
            VALUES                          (@CompanyId, @DocType, @year, @next);
        END
    COMMIT TRANSACTION;
    SET @DocNo = CONCAT(@prefix, '-', @year, '-', RIGHT(CONCAT('00000', @next), 5));
END


GO
/* ---------- attached PDFs ---------- */
IF OBJECT_ID(N'dbo.AccDocumentFiles', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.AccDocumentFiles (
            Id          BIGINT         IDENTITY (1, 1) NOT NULL CONSTRAINT PK_AccDocumentFiles PRIMARY KEY,
            CompanyId   BIGINT         NOT NULL,
            DocumentId  BIGINT         NOT NULL CONSTRAINT FK_AccDocumentFiles_Doc FOREIGN KEY REFERENCES dbo.AccDocuments (Id) ON DELETE CASCADE,
            FileName    NVARCHAR (260) NOT NULL,
            StoredName  NVARCHAR (100) NOT NULL,
            ContentType NVARCHAR (100) CONSTRAINT DF_AccDocumentFiles_Type DEFAULT ('application/pdf') NOT NULL,
            SizeBytes   BIGINT         NOT NULL,
            UploadedAt  DATETIME2      CONSTRAINT DF_AccDocumentFiles_At DEFAULT (SYSUTCDATETIME()) NOT NULL,
            UploadedBy  NVARCHAR (100) NULL
        );
        CREATE INDEX IX_AccDocumentFiles_Doc
            ON dbo.AccDocumentFiles(DocumentId);
    END


GO
/* ---------- links from a line back to the line it was copied from, and to a stock item ---------- */
IF COL_LENGTH(N'dbo.AccDocumentLines', N'SourceLineId') IS NULL
    ALTER TABLE dbo.AccDocumentLines
        ADD SourceLineId BIGINT NULL;

IF COL_LENGTH(N'dbo.AccDocumentLines', N'ItemId') IS NULL
    ALTER TABLE dbo.AccDocumentLines
        ADD ItemId BIGINT NULL;


GO
IF NOT EXISTS (SELECT 1
               FROM   sys.indexes
               WHERE  name = N'IX_AccDocumentLines_SourceLine')
    CREATE INDEX IX_AccDocumentLines_SourceLine
        ON dbo.AccDocumentLines(SourceLineId) WHERE SourceLineId IS NOT NULL;


GO
/* ---------- items and stock ---------- */
IF OBJECT_ID(N'dbo.AccItems', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.AccItems (
            Id           BIGINT          IDENTITY (1, 1) NOT NULL CONSTRAINT PK_AccItems PRIMARY KEY,
            CompanyId    BIGINT          NOT NULL,
            Code         NVARCHAR (40)   NOT NULL,
            Name         NVARCHAR (200)  NOT NULL,
            Description  NVARCHAR (500)  NULL,
            Unit         NVARCHAR (20)   NULL,
            DefaultCost  DECIMAL (18, 4) CONSTRAINT DF_AccItems_Cost DEFAULT (0) NOT NULL,
            DefaultPrice DECIMAL (18, 4) CONSTRAINT DF_AccItems_Price DEFAULT (0) NOT NULL,
            TracksStock  BIT             CONSTRAINT DF_AccItems_Stock DEFAULT (1) NOT NULL,
            TracksSerial BIT             CONSTRAINT DF_AccItems_TracksSerial DEFAULT (0) NOT NULL,
            ReorderLevel DECIMAL (18, 4) NULL,
            IsActive     BIT             CONSTRAINT DF_AccItems_Active DEFAULT (1) NOT NULL,
            CreatedAt    DATETIME2       CONSTRAINT DF_AccItems_CreatedAt DEFAULT (SYSUTCDATETIME()) NOT NULL,
            CreatedBy    NVARCHAR (100)  NULL,
            UpdatedAt    DATETIME2       NULL,
            UpdatedBy    NVARCHAR (100)  NULL,
            CONSTRAINT UQ_AccItems_Code UNIQUE (CompanyId, Code)
        );
    END


GO
IF COL_LENGTH(N'dbo.AccItems', N'TracksSerial') IS NULL
    ALTER TABLE dbo.AccItems
        ADD TracksSerial BIT CONSTRAINT DF_AccItems_TracksSerial DEFAULT (0) NOT NULL;


GO
IF OBJECT_ID(N'dbo.AccStockMovements', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.AccStockMovements (
            Id           BIGINT          IDENTITY (1, 1) NOT NULL CONSTRAINT PK_AccStockMovements PRIMARY KEY,
            CompanyId    BIGINT          NOT NULL,
            ItemId       BIGINT          NOT NULL CONSTRAINT FK_AccStockMovements_Item FOREIGN KEY REFERENCES dbo.AccItems (Id),
            MovementDate DATE            NOT NULL,
            Quantity     DECIMAL (18, 4) NOT NULL, -- + in, - out
            MovementType NVARCHAR (20)   NOT NULL, -- Purchase, Sale, Return, Adjustment
            UnitCost     DECIMAL (18, 4) NULL,
            SourceType   NVARCHAR (10)   NULL, -- DO, GRN, ADJ
            SourceId     BIGINT          NULL,
            Notes        NVARCHAR (300)  NULL,
            CreatedAt    DATETIME2       CONSTRAINT DF_AccStockMovements_At DEFAULT (SYSUTCDATETIME()) NOT NULL,
            CreatedBy    NVARCHAR (100)  NULL,
            CONSTRAINT CK_AccStockMovements_Qty CHECK (Quantity <> 0)
        );
        CREATE INDEX IX_AccStockMovements_Item
            ON dbo.AccStockMovements(CompanyId, ItemId);
    END


GO
IF OBJECT_ID(N'dbo.AccStockDocuments', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.AccStockDocuments (
            Id               BIGINT          IDENTITY (1, 1) NOT NULL CONSTRAINT PK_AccStockDocuments PRIMARY KEY,
            CompanyId        BIGINT          NOT NULL,
            Kind             NVARCHAR (5)    NOT NULL, -- DO or GRN
            DocNo            NVARCHAR (40)   NOT NULL,
            ContactId        BIGINT          NOT NULL CONSTRAINT FK_AccStockDocuments_Contact FOREIGN KEY REFERENCES dbo.AccContacts (Id),
            SourceDocumentId BIGINT          NOT NULL CONSTRAINT FK_AccStockDocuments_Source FOREIGN KEY REFERENCES dbo.AccDocuments (Id),
            DocDate          DATE            NOT NULL,
            DeliveryAddress  NVARCHAR (500)  NULL,
            Status           NVARCHAR (20)   CONSTRAINT DF_AccStockDocuments_Status DEFAULT ('Draft') NOT NULL,
            Notes            NVARCHAR (1000) NULL,
            CreatedAt        DATETIME2       CONSTRAINT DF_AccStockDocuments_CreatedAt DEFAULT (SYSUTCDATETIME()) NOT NULL,
            CreatedBy        NVARCHAR (100)  NULL,
            UpdatedAt        DATETIME2       NULL,
            UpdatedBy        NVARCHAR (100)  NULL,
            PostedAt         DATETIME2       NULL,
            PostedBy         NVARCHAR (100)  NULL,
            CancelledAt      DATETIME2       NULL,
            CancelledBy      NVARCHAR (100)  NULL,
            CancelReason     NVARCHAR (300)  NULL,
            RowVersion       ROWVERSION      NOT NULL,
            CONSTRAINT UQ_AccStockDocuments_No UNIQUE (CompanyId, Kind, DocNo),
            CONSTRAINT CK_AccStockDocuments_Kind CHECK (Kind IN ('DO', 'GRN')),
            CONSTRAINT CK_AccStockDocuments_Status CHECK (Status IN ('Draft', 'Posted', 'Cancelled'))
        );
        CREATE INDEX IX_AccStockDocuments_Source
            ON dbo.AccStockDocuments(SourceDocumentId);
    END


GO
IF OBJECT_ID(N'dbo.AccStockDocumentLines', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.AccStockDocumentLines (
            Id              BIGINT          IDENTITY (1, 1) NOT NULL CONSTRAINT PK_AccStockDocumentLines PRIMARY KEY,
            StockDocumentId BIGINT          NOT NULL CONSTRAINT FK_AccStockDocumentLines_Doc FOREIGN KEY REFERENCES dbo.AccStockDocuments (Id) ON DELETE CASCADE,
            LineNumber      INT             NOT NULL,
            ItemId          BIGINT          NOT NULL CONSTRAINT FK_AccStockDocumentLines_Item FOREIGN KEY REFERENCES dbo.AccItems (Id),
            SourceLineId    BIGINT          NULL,
            Description     NVARCHAR (500)  NOT NULL,
            Quantity        DECIMAL (18, 4) NOT NULL,
            Unit            NVARCHAR (20)   NULL,
            SerialText      NVARCHAR (MAX)  NULL, -- serial numbers typed on the draft, one per line
            CONSTRAINT CK_AccStockDocumentLines_Qty CHECK (Quantity > 0)
        );
        CREATE INDEX IX_AccStockDocumentLines_Source
            ON dbo.AccStockDocumentLines(SourceLineId) WHERE SourceLineId IS NOT NULL;
    END


GO
IF OBJECT_ID(N'dbo.AccSerials', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.AccSerials (
            Id              BIGINT         IDENTITY (1, 1) NOT NULL CONSTRAINT PK_AccSerials PRIMARY KEY,
            CompanyId       BIGINT         NOT NULL,
            ItemId          BIGINT         NOT NULL CONSTRAINT FK_AccSerials_Item FOREIGN KEY REFERENCES dbo.AccItems (Id),
            SerialNo        NVARCHAR (100) NOT NULL,
            Status          NVARCHAR (10)  CONSTRAINT DF_AccSerials_Status DEFAULT ('InStock') NOT NULL,
            ReceivedAt      DATE           NULL,
            ReceivedLineId  BIGINT         NULL,
            DeliveredLineId BIGINT         NULL,
            SoldAt          DATE           NULL,
            CustomerId      BIGINT         NULL,
            CreatedAt       DATETIME2      CONSTRAINT DF_AccSerials_At DEFAULT (SYSUTCDATETIME()) NOT NULL,
            CONSTRAINT UQ_AccSerials UNIQUE (CompanyId, ItemId, SerialNo),
            CONSTRAINT CK_AccSerials_Status CHECK (Status IN ('InStock', 'Sold', 'Removed'))
        );
        CREATE INDEX IX_AccSerials_Delivered
            ON dbo.AccSerials(DeliveredLineId) WHERE DeliveredLineId IS NOT NULL;
    END


GO
/* ---------- sidebar modules and rights for the stock pages ---------- */
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1
               FROM   dbo.hrms_setup_versions
               WHERE  version_key = 'ACCOUNTING_V2')
    BEGIN
        DECLARE @group AS BIGINT, @stock AS BIGINT;
        SELECT @group = id
        FROM   dbo.modules
        WHERE  module_code = 'ACCOUNTING'
               AND deleted_at IS NULL;
        IF @group IS NULL
            THROW 55303, 'Run the Accounting V1 script first.', 1;
        IF NOT EXISTS (SELECT 1
                       FROM   dbo.modules
                       WHERE  module_code = 'ACC_STOCK')
            INSERT  dbo.modules (
                module_code,
                module_name,
                parent_module_id,
                sort_order,
                is_active,
                created_at,
                module_type,
                route_slug,
                supports_create,
                supports_edit,
                supports_delete,
                supports_approve,
                supports_export,
                is_sensitive,
                is_system,
                workspace_scope,
                data_scope
            )
            VALUES              ('ACC_STOCK', N'Stock', @group, 3, 1, SYSDATETIMEOFFSET(), 'GROUP', NULL, 0, 0, 0, 0, 0, 0, 1, 'COMPANY', 'COMPANY');
        SELECT @stock = id
        FROM   dbo.modules
        WHERE  module_code = 'ACC_STOCK'
               AND deleted_at IS NULL;
        IF @stock IS NULL
            THROW 55304, 'The Stock section is deleted. Resolve its metadata before installation.', 1;
        -- Approve = stock adjustments (items) and cancelling a delivery order.
        DECLARE @pages TABLE (
            code        VARCHAR (60)  ,
            name        NVARCHAR (100),
            slug        VARCHAR (100) ,
            sort        INT           ,
            can_create  BIT           ,
            can_edit    BIT           ,
            can_delete  BIT           ,
            can_approve BIT           );
        INSERT  @pages
        VALUES ('ACC_ITEMS', N'Items and Stock', 'acc-items', 1, 1, 1, 0, 1),
               ('ACC_DELIVERY_ORDERS', N'Delivery Orders', 'acc-delivery-orders', 2, 1, 1, 1, 1),
               ('ACC_GOODS_RECEIVED', N'Goods Received Notes', 'acc-goods-received', 3, 1, 1, 1, 0);
        -- Reuse previously registered routes even when an older release used another code.
        -- Keep their IDs and existing grants instead of inserting duplicate menu pages.
        UPDATE m
        SET    parent_module_id = @stock,
               sort_order       = p.sort,
               module_name      = p.name,
               supports_create  = p.can_create,
               supports_edit    = p.can_edit,
               supports_delete  = p.can_delete,
               supports_approve = p.can_approve
        FROM   dbo.modules AS m
               INNER JOIN
               @pages AS p
               ON m.route_slug = p.slug
        WHERE  m.deleted_at IS NULL;
        INSERT dbo.modules (
            module_code,
            module_name,
            parent_module_id,
            sort_order,
            is_active,
            created_at,
            module_type,
            route_slug,
            supports_create,
            supports_edit,
            supports_delete,
            supports_approve,
            supports_export,
            is_sensitive,
            is_system,
            workspace_scope,
            data_scope
        )
        SELECT p.code,
               p.name,
               @stock,
               p.sort,
               1,
               SYSDATETIMEOFFSET(),
               'PAGE',
               p.slug,
               p.can_create,
               p.can_edit,
               p.can_delete,
               p.can_approve,
               0,
               0,
               1,
               'COMPANY',
               'COMPANY'
        FROM   @pages AS p
        WHERE  NOT EXISTS (SELECT 1
                           FROM   dbo.modules AS m
                           WHERE  m.module_code = p.code
                                  OR m.route_slug = p.slug);
        -- Seed only from an existing saved Purchase Orders grant in the same company.
        -- Never give new accounting rights to every HR/admin role by role code alone.
        INSERT dbo.role_module_permissions (
            company_id,
            role_id,
            module_id,
            can_view,
            can_create,
            can_edit,
            can_delete,
            can_approve,
            can_export,
            can_view_sensitive
        )
        SELECT src.company_id,
               src.role_id,
               m.id,
               src.can_view,
               CAST (src.can_create & m.supports_create AS BIT),
               CAST (src.can_edit & m.supports_edit AS BIT),
               CAST (src.can_delete & m.supports_delete AS BIT),
               CAST (src.can_approve & m.supports_approve AS BIT),
               0,
               0
        FROM   dbo.role_module_permissions AS src
               INNER JOIN
               dbo.modules AS source_module
               ON source_module.id = src.module_id
                  AND source_module.module_code = 'ACC_PO'
               INNER JOIN
               dbo.modules AS m
               ON m.id = @stock
                  OR m.parent_module_id = @stock
        WHERE  src.company_id IS NOT NULL
               AND src.can_view = 1
               AND m.deleted_at IS NULL
               AND NOT EXISTS (SELECT 1
                               FROM   dbo.role_module_permissions AS p
                               WHERE  p.company_id = src.company_id
                                      AND p.role_id = src.role_id
                                      AND p.module_id = m.id);
        INSERT  dbo.hrms_setup_versions (
            version_key
        )
        VALUES                          ('ACCOUNTING_V2');
    END

COMMIT TRANSACTION;


GO
PRINT 'Accounting V2 (attachments, items, stock, delivery orders, goods received) is ready.';