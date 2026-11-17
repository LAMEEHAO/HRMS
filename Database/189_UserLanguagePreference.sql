/* HQ HRMS - Interface language preference (English / Chinese / Malay).
   Stores the language each user picked with the EN | 中文 | BM switcher so it follows
   them across devices and is used for e-mails sent to them. Safe to run repeatedly. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'dbo.user_preferences', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.user_preferences
    (
        user_id            bigint            NOT NULL CONSTRAINT PK_user_preferences PRIMARY KEY,
        preferred_language varchar(10)       NULL,
        updated_at         datetimeoffset(7) NOT NULL CONSTRAINT DF_user_preferences_updated_at DEFAULT (SYSDATETIMEOFFSET()),
        CONSTRAINT FK_user_preferences_users FOREIGN KEY (user_id) REFERENCES dbo.users(id) ON DELETE CASCADE,
        CONSTRAINT CK_user_preferences_language CHECK (preferred_language IS NULL OR preferred_language IN ('en', 'zh-CN', 'ms'))
    );
END
GO
