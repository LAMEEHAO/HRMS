SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.form_submission_tokens', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.form_submission_tokens
    (
        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_form_submission_tokens PRIMARY KEY,
        token_hash binary(32) NOT NULL,
        user_id bigint NOT NULL,
        company_id bigint NOT NULL,
        purpose varchar(100) NOT NULL,
        expires_at datetimeoffset(7) NOT NULL,
        consumed_at datetimeoffset(7) NULL,
        created_at datetimeoffset(7) NOT NULL CONSTRAINT DF_form_submission_tokens_created_at DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_form_submission_tokens_hash UNIQUE (token_hash),
        CONSTRAINT FK_form_submission_tokens_user FOREIGN KEY (user_id) REFERENCES dbo.users(id),
        CONSTRAINT FK_form_submission_tokens_company FOREIGN KEY (company_id) REFERENCES dbo.companies(id)
    );
    CREATE INDEX IX_form_submission_tokens_owner
        ON dbo.form_submission_tokens(user_id, company_id, purpose, expires_at);
END;

COMMIT TRANSACTION;
