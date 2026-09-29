/*
    True Global -> company parameter inheritance.

    Existing company parameter rows were automatically cloned from Global and
    therefore are not explicit overrides. The one-time migration marks them as
    inherited. Future company edits set is_override = 1 in the application.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
    THROW 53500, 'dbo.system_settings is missing.', 1;
GO

IF COL_LENGTH(N'dbo.system_settings', N'is_override') IS NULL
BEGIN
    ALTER TABLE dbo.system_settings ADD is_override bit NOT NULL
        CONSTRAINT DF_system_settings_override DEFAULT (0);
END;
GO

IF OBJECT_ID(N'dbo.hrms_setup_versions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.hrms_setup_versions
    (
        version_key varchar(100) NOT NULL CONSTRAINT PK_hrms_setup_versions PRIMARY KEY,
        applied_at datetimeoffset NOT NULL CONSTRAINT DF_hrms_setup_versions_applied_at DEFAULT sysdatetimeoffset()
    );
END;
GO

BEGIN TRANSACTION;

IF NOT EXISTS
(
    SELECT 1 FROM dbo.hrms_setup_versions
    WHERE version_key = 'SYSTEM_PARAMETER_INHERITANCE_20260929_V1'
)
BEGIN
    /* Before this feature existed, every company row was an automatic copy;
       none represented an explicit user-selected override. */
    UPDATE dbo.system_settings
    SET is_override = 0
    WHERE setting_key LIKE 'parameter.%'
      AND deleted_at IS NULL;

    INSERT INTO dbo.hrms_setup_versions(version_key)
    VALUES ('SYSTEM_PARAMETER_INHERITANCE_20260929_V1');
END;

COMMIT TRANSACTION;
GO

PRINT 'System parameter inheritance is ready.';
GO
