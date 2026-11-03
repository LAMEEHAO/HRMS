/*
    HQ HRMS - Accounting module (Purchase / Procurement and Sales)

    Purchase side : Request for Quotation (RFQ) -> Purchase Order (PO) -> Purchase Invoice (Vendor Bill)
    Sales side    : Sales Quotation -> Customer Purchase Order (Sales Order) -> Sales Invoice

    Creates the tables, the document-number procedure, the Accounting sidebar group (with a
    Purchase / Procurement and a Sales section) and the initial role permissions.

    SQL Server. Safe to run more than once. Run it before deploying the matching code, then grant other
    roles access in Access Right Setup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ------------------------------------------------------------------ contacts: suppliers and customers */
IF OBJECT_ID(N'dbo.AccContacts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccContacts
    (
        Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccContacts PRIMARY KEY,
        CompanyId        bigint         NOT NULL,
        Code             nvarchar(30)   NULL,
        Name             nvarchar(200)  NOT NULL,
        ContactPerson    nvarchar(150)  NULL,
        Email            nvarchar(200)  NULL,
        Phone            nvarchar(50)   NULL,
        Address          nvarchar(500)  NULL,
        TaxNo            nvarchar(50)   NULL,
        PaymentTermsDays int            NOT NULL CONSTRAINT DF_AccContacts_Terms DEFAULT (30),
        IsSupplier       bit            NOT NULL CONSTRAINT DF_AccContacts_IsSupplier DEFAULT (0),
        IsCustomer       bit            NOT NULL CONSTRAINT DF_AccContacts_IsCustomer DEFAULT (0),
        IsActive         bit            NOT NULL CONSTRAINT DF_AccContacts_IsActive DEFAULT (1),
        CreatedAt        datetime2      NOT NULL CONSTRAINT DF_AccContacts_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CreatedBy        nvarchar(100)  NULL,
        UpdatedAt        datetime2      NULL,
        UpdatedBy        nvarchar(100)  NULL,
        CONSTRAINT CK_AccContacts_Role CHECK (IsSupplier = 1 OR IsCustomer = 1),
        CONSTRAINT CK_AccContacts_Terms CHECK (PaymentTermsDays BETWEEN 0 AND 365)
    );

    CREATE INDEX IX_AccContacts_Company_Name ON dbo.AccContacts (CompanyId, Name);
    CREATE UNIQUE INDEX UX_AccContacts_Company_Code ON dbo.AccContacts (CompanyId, Code) WHERE Code IS NOT NULL;
END;
GO

/* ------------------------------------------------------------------ documents (all six types) */
IF OBJECT_ID(N'dbo.AccDocuments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccDocuments
    (
        Id               bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccDocuments PRIMARY KEY,
        CompanyId        bigint         NOT NULL,
        DocType          varchar(10)    NOT NULL,
        DocNo            nvarchar(40)   NOT NULL,
        ContactId        bigint         NOT NULL CONSTRAINT FK_AccDocuments_Contact REFERENCES dbo.AccContacts (Id),
        IssueDate        date           NOT NULL,
        DueDate          date           NULL,
        ReferenceNo      nvarchar(100)  NULL,
        Currency         char(3)        NOT NULL CONSTRAINT DF_AccDocuments_Currency DEFAULT ('MYR'),
        Status           varchar(20)    NOT NULL,
        SourceDocumentId bigint         NULL CONSTRAINT FK_AccDocuments_Source REFERENCES dbo.AccDocuments (Id),
        Notes            nvarchar(1000) NULL,
        Terms            nvarchar(1000) NULL,
        Subtotal         decimal(18,2)  NOT NULL CONSTRAINT DF_AccDocuments_Subtotal DEFAULT (0),
        DiscountTotal    decimal(18,2)  NOT NULL CONSTRAINT DF_AccDocuments_Discount DEFAULT (0),
        TaxTotal         decimal(18,2)  NOT NULL CONSTRAINT DF_AccDocuments_Tax DEFAULT (0),
        Total            decimal(18,2)  NOT NULL CONSTRAINT DF_AccDocuments_Total DEFAULT (0),
        AmountPaid       decimal(18,2)  NOT NULL CONSTRAINT DF_AccDocuments_Paid DEFAULT (0),
        CreatedAt        datetime2      NOT NULL CONSTRAINT DF_AccDocuments_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CreatedBy        nvarchar(100)  NULL,
        UpdatedAt        datetime2      NULL,
        UpdatedBy        nvarchar(100)  NULL,
        RowVersion       rowversion     NOT NULL,
        CONSTRAINT CK_AccDocuments_Type CHECK (DocType IN ('RFQ','PO','VBILL','SQUOTE','SORDER','SINV')),
        CONSTRAINT CK_AccDocuments_Amounts CHECK (Total >= 0 AND AmountPaid >= 0)
    );

    CREATE UNIQUE INDEX UX_AccDocuments_Company_Type_No ON dbo.AccDocuments (CompanyId, DocType, DocNo);
    CREATE INDEX IX_AccDocuments_Company_Type_Date ON dbo.AccDocuments (CompanyId, DocType, IssueDate DESC);
    CREATE INDEX IX_AccDocuments_Contact ON dbo.AccDocuments (ContactId);
    CREATE INDEX IX_AccDocuments_Source ON dbo.AccDocuments (SourceDocumentId) WHERE SourceDocumentId IS NOT NULL;
END;
GO

IF OBJECT_ID(N'dbo.AccDocumentLines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccDocumentLines
    (
        Id              bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccDocumentLines PRIMARY KEY,
        DocumentId      bigint         NOT NULL CONSTRAINT FK_AccDocumentLines_Document
                                           REFERENCES dbo.AccDocuments (Id) ON DELETE CASCADE,
        LineNumber      int            NOT NULL,
        Description     nvarchar(500)  NOT NULL,
        Quantity        decimal(18,4)  NOT NULL,
        Unit            nvarchar(20)   NULL,
        UnitPrice       decimal(18,4)  NOT NULL,
        DiscountPercent decimal(5,2)   NOT NULL CONSTRAINT DF_AccDocumentLines_Disc DEFAULT (0),
        TaxPercent      decimal(5,2)   NOT NULL CONSTRAINT DF_AccDocumentLines_Tax DEFAULT (0),
        LineSubtotal    decimal(18,2)  NOT NULL,   -- quantity x unit price
        LineDiscount    decimal(18,2)  NOT NULL,
        LineTax         decimal(18,2)  NOT NULL,
        LineTotal       decimal(18,2)  NOT NULL,   -- subtotal - discount + tax
        CONSTRAINT CK_AccDocumentLines_Qty CHECK (Quantity > 0 AND UnitPrice >= 0),
        CONSTRAINT CK_AccDocumentLines_Pct CHECK (DiscountPercent BETWEEN 0 AND 100 AND TaxPercent BETWEEN 0 AND 100)
    );

    CREATE INDEX IX_AccDocumentLines_Document ON dbo.AccDocumentLines (DocumentId, LineNumber);
END;
GO

/* ------------------------------------------------------------------ payments against bills and invoices */
IF OBJECT_ID(N'dbo.AccPayments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccPayments
    (
        Id          bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccPayments PRIMARY KEY,
        CompanyId   bigint         NOT NULL,
        DocumentId  bigint         NOT NULL CONSTRAINT FK_AccPayments_Document
                                       REFERENCES dbo.AccDocuments (Id) ON DELETE CASCADE,
        PaymentDate date           NOT NULL,
        Amount      decimal(18,2)  NOT NULL,
        Method      nvarchar(30)   NOT NULL,
        Reference   nvarchar(100)  NULL,
        Notes       nvarchar(300)  NULL,
        CreatedAt   datetime2      NOT NULL CONSTRAINT DF_AccPayments_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CreatedBy   nvarchar(100)  NULL,
        CONSTRAINT CK_AccPayments_Amount CHECK (Amount > 0)
    );

    CREATE INDEX IX_AccPayments_Document ON dbo.AccPayments (DocumentId, PaymentDate);
END;
GO

/* ------------------------------------------------------------------ activity log per document */
IF OBJECT_ID(N'dbo.AccDocumentHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccDocumentHistory
    (
        Id         bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_AccDocumentHistory PRIMARY KEY,
        DocumentId bigint         NOT NULL CONSTRAINT FK_AccDocumentHistory_Document
                                      REFERENCES dbo.AccDocuments (Id) ON DELETE CASCADE,
        ActionAt   datetime2      NOT NULL CONSTRAINT DF_AccDocumentHistory_At DEFAULT (SYSUTCDATETIME()),
        ActionBy   nvarchar(100)  NULL,
        Action     nvarchar(60)   NOT NULL,
        FromStatus varchar(20)    NULL,
        ToStatus   varchar(20)    NULL,
        Note       nvarchar(500)  NULL
    );

    CREATE INDEX IX_AccDocumentHistory_Document ON dbo.AccDocumentHistory (DocumentId, ActionAt);
END;
GO

/* ------------------------------------------------------------------ document numbers */
IF OBJECT_ID(N'dbo.AccDocumentCounters', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccDocumentCounters
    (
        CompanyId   bigint      NOT NULL,
        DocType     varchar(10) NOT NULL,
        CounterYear smallint    NOT NULL,
        LastValue   int         NOT NULL,
        CONSTRAINT PK_AccDocumentCounters PRIMARY KEY (CompanyId, DocType, CounterYear)
    );
END;
GO

-- Next number for a company, document type and year, for example PO-2026-00007.
-- The row is locked while it is read and incremented, so two people never get the same number.
CREATE OR ALTER PROCEDURE dbo.usp_Acc_NextDocumentNumber
    @CompanyId bigint,
    @DocType   varchar(10),
    @DocDate   date,
    @DocNo     nvarchar(40) OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @prefix varchar(10) = CASE @DocType
        WHEN 'RFQ'    THEN 'RFQ'
        WHEN 'PO'     THEN 'PO'
        WHEN 'VBILL'  THEN 'BILL'
        WHEN 'SQUOTE' THEN 'QT'
        WHEN 'SORDER' THEN 'SO'
        WHEN 'SINV'   THEN 'INV'
        ELSE NULL END;

    IF @prefix IS NULL
        THROW 55310, 'Unsupported accounting document type.', 1;

    DECLARE @year smallint = YEAR(@DocDate);
    DECLARE @next int;

    BEGIN TRANSACTION;

    UPDATE dbo.AccDocumentCounters WITH (UPDLOCK, HOLDLOCK)
    SET @next = LastValue = LastValue + 1
    WHERE CompanyId = @CompanyId AND DocType = @DocType AND CounterYear = @year;

    IF @@ROWCOUNT = 0
    BEGIN
        SET @next = 1;
        INSERT dbo.AccDocumentCounters (CompanyId, DocType, CounterYear, LastValue)
        VALUES (@CompanyId, @DocType, @year, @next);
    END;

    COMMIT TRANSACTION;

    SET @DocNo = CONCAT(@prefix, '-', @year, '-', RIGHT(CONCAT('00000', @next), 5));
END;
GO

/* ------------------------------------------------------------------ sidebar modules and permissions */
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'ACCOUNTING_V1')
BEGIN
    DECLARE @group bigint, @purchase bigint, @sales bigint;

    -- Top level group: Accounting
    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'ACCOUNTING')
        INSERT dbo.modules (module_code, module_name, parent_module_id, sort_order, is_active, created_at, module_type, icon_key,
                            supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive,
                            is_system, workspace_scope, data_scope)
        SELECT 'ACCOUNTING', 'Accounting', NULL, COALESCE(MAX(sort_order), 0) + 1, 1, SYSDATETIMEOFFSET(), 'GROUP', 'wallet',
               0, 0, 0, 0, 0, 0, 1, 'COMPANY', 'COMPANY'
        FROM dbo.modules WHERE parent_module_id IS NULL;

    SELECT @group = id FROM dbo.modules WHERE module_code = 'ACCOUNTING' AND deleted_at IS NULL;
    IF @group IS NULL
        THROW 55301, 'The Accounting module is deleted. Resolve its metadata before installation.', 1;

    -- Sections inside the group
    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'ACC_PURCHASE')
        INSERT dbo.modules (module_code, module_name, parent_module_id, sort_order, is_active, created_at, module_type, route_slug,
                            supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive,
                            is_system, workspace_scope, data_scope)
        VALUES ('ACC_PURCHASE', N'Purchase / Procurement', @group, 1, 1, SYSDATETIMEOFFSET(), 'GROUP', NULL,
                0, 0, 0, 0, 0, 0, 1, 'COMPANY', 'COMPANY');

    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'ACC_SALES')
        INSERT dbo.modules (module_code, module_name, parent_module_id, sort_order, is_active, created_at, module_type, route_slug,
                            supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive,
                            is_system, workspace_scope, data_scope)
        VALUES ('ACC_SALES', N'Sales', @group, 2, 1, SYSDATETIMEOFFSET(), 'GROUP', NULL,
                0, 0, 0, 0, 0, 0, 1, 'COMPANY', 'COMPANY');

    SELECT @purchase = id FROM dbo.modules WHERE module_code = 'ACC_PURCHASE' AND deleted_at IS NULL;
    SELECT @sales    = id FROM dbo.modules WHERE module_code = 'ACC_SALES'    AND deleted_at IS NULL;
    IF @purchase IS NULL OR @sales IS NULL
        THROW 55302, 'An Accounting section is deleted. Resolve its metadata before installation.', 1;

    -- Pages. "Approve" is the right to issue purchase orders and to post / issue bills and invoices.
    DECLARE @pages TABLE (code varchar(60), name nvarchar(100), slug varchar(100), parent char(1), sort int,
                          can_create bit, can_edit bit, can_delete bit, can_approve bit);
    INSERT @pages VALUES
        ('ACC_SUPPLIERS',     N'Suppliers',                 'acc-suppliers',      'P', 1, 1, 1, 1, 0),
        ('ACC_RFQ',           N'Request for Quotation',     'purchase-rfq',       'P', 2, 1, 1, 1, 0),
        ('ACC_PO',            N'Purchase Orders',           'purchase-orders',    'P', 3, 1, 1, 1, 1),
        ('ACC_VENDOR_BILLS',  N'Purchase Invoices',         'purchase-invoices',  'P', 4, 1, 1, 1, 1),
        ('ACC_CUSTOMERS',     N'Customers',                 'acc-customers',      'S', 1, 1, 1, 1, 0),
        ('ACC_SALES_QUOTES',  N'Sales Quotations',          'sales-quotations',   'S', 2, 1, 1, 1, 0),
        ('ACC_SALES_ORDERS',  N'Customer Purchase Orders',  'sales-orders',       'S', 3, 1, 1, 1, 0),
        ('ACC_SALES_INVOICES',N'Sales Invoices',            'sales-invoices',     'S', 4, 1, 1, 1, 1);

    INSERT dbo.modules (module_code, module_name, parent_module_id, sort_order, is_active, created_at, module_type, route_slug,
                        supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive,
                        is_system, workspace_scope, data_scope)
    SELECT p.code, p.name, CASE p.parent WHEN 'P' THEN @purchase ELSE @sales END, p.sort, 1, SYSDATETIMEOFFSET(), 'PAGE', p.slug,
           p.can_create, p.can_edit, p.can_delete, p.can_approve, 0, 0, 1, 'COMPANY', 'COMPANY'
    FROM @pages p
    WHERE NOT EXISTS (SELECT 1 FROM dbo.modules m WHERE m.module_code = p.code);

    -- Initial rights: administrators and HR managers. Other roles are granted in Access Right Setup.
    DECLARE @scopes TABLE (company_id bigint NULL);
    INSERT @scopes VALUES (NULL);
    INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;

    INSERT dbo.role_module_permissions (company_id, role_id, module_id, can_view, can_create, can_edit, can_delete,
                                        can_approve, can_export, can_view_sensitive)
    SELECT s.company_id, r.id, m.id, 1, m.supports_create, m.supports_edit, m.supports_delete, m.supports_approve, 0, 0
    FROM @scopes s
    CROSS JOIN dbo.roles r
    CROSS JOIN dbo.modules m
    WHERE r.deleted_at IS NULL AND m.deleted_at IS NULL
      AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
      AND (m.id IN (@group, @purchase, @sales) OR m.parent_module_id IN (@purchase, @sales))
      AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions p
                      WHERE p.role_id = r.id AND p.module_id = m.id
                        AND (p.company_id = s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));

    INSERT dbo.hrms_setup_versions (version_key) VALUES ('ACCOUNTING_V1');
END;

COMMIT TRANSACTION;
GO

PRINT 'Accounting tables, document numbering, sidebar modules and initial permissions are ready.';
GO
