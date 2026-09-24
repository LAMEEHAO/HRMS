/*
    Adds only the password-reset token store required by this login feature.
    It deliberately does NOT create or replace dbo.users, dbo.employees,
    dbo.roles, or dbo.user_roles.

    Uses the bigint identifier standard shared by dbo.users and the rest of HRMS.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

IF OBJECT_ID(N'dbo.seq_password_reset_tokens', N'SO') IS NULL
BEGIN
    CREATE SEQUENCE dbo.seq_password_reset_tokens
        AS bigint
        START WITH 1
        INCREMENT BY 1;
END;

IF OBJECT_ID(N'dbo.password_reset_tokens', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.password_reset_tokens
    (
        id                   bigint NOT NULL
            CONSTRAINT DF_password_reset_tokens_id DEFAULT (NEXT VALUE FOR dbo.seq_password_reset_tokens),
        user_id              bigint NOT NULL,
        token_hash           char(64)      NOT NULL,
        expires_at           datetimeoffset NOT NULL,
        used_at              datetimeoffset NULL,
        requested_ip_address varchar(45)   NULL,
        revoked_at           datetimeoffset NULL,
        created_at           datetimeoffset NOT NULL CONSTRAINT DF_password_reset_tokens_created_at DEFAULT SYSUTCDATETIME(),
        updated_at           datetimeoffset NOT NULL CONSTRAINT DF_password_reset_tokens_updated_at DEFAULT SYSUTCDATETIME(),
        deleted_at           datetimeoffset NULL,
        CONSTRAINT PK_password_reset_tokens PRIMARY KEY (id),
        CONSTRAINT FK_password_reset_tokens_users FOREIGN KEY (user_id) REFERENCES dbo.users(id),
        CONSTRAINT CK_password_reset_tokens_expiry CHECK (expires_at > created_at)
    );

    CREATE UNIQUE INDEX UX_password_reset_tokens_token_hash
        ON dbo.password_reset_tokens(token_hash);

    CREATE INDEX IX_password_reset_tokens_user_expiry
        ON dbo.password_reset_tokens(user_id, expires_at DESC)
        INCLUDE (used_at, revoked_at, deleted_at);
END;

COMMIT TRANSACTION;
