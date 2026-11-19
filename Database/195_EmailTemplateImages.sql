/* HQ HRMS - Reusable inline images for Global & Company email templates.
   Images with company_id IS NULL belong to Global templates and are visible as
   shared assets across company templates. Encrypted image bytes are stored as
   varbinary(max) and referenced in template bodies via [[img:<32hex>]] tokens.
   Safe to run repeatedly. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'dbo.system_email_template_images', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.system_email_template_images
    (
        id           uniqueidentifier  NOT NULL CONSTRAINT PK_system_email_template_images PRIMARY KEY,
        company_id   bigint            NULL,
        file_name    nvarchar(120)     NOT NULL,
        content_type varchar(32)       NOT NULL,
        content      varbinary(max)    NOT NULL,
        width        int               NOT NULL,
        height       int               NOT NULL,
        created_at   datetimeoffset(7) NOT NULL CONSTRAINT DF_system_email_template_images_created_at DEFAULT (SYSDATETIMEOFFSET()),
        created_by   bigint            NOT NULL,
        CONSTRAINT FK_system_email_template_images_company FOREIGN KEY (company_id) REFERENCES dbo.companies(id),
        CONSTRAINT FK_system_email_template_images_actor FOREIGN KEY (created_by) REFERENCES dbo.users(id),
        CONSTRAINT CK_system_email_template_images_type CHECK (content_type IN ('image/png', 'image/jpeg', 'image/webp')),
        CONSTRAINT CK_system_email_template_images_size CHECK (DATALENGTH(content) BETWEEN 1 AND 2600000 AND width BETWEEN 1 AND 2000 AND height BETWEEN 1 AND 2000)
    );
    CREATE INDEX IX_system_email_template_images_scope_created
        ON dbo.system_email_template_images(company_id, created_at DESC);
    CREATE INDEX IX_system_email_template_images_actor_created
        ON dbo.system_email_template_images(created_by, created_at);
END
GO
