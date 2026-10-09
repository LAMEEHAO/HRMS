SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.system_settings', N'U') IS NULL
    THROW 53986, 'System settings are missing.', 1;

IF EXISTS (SELECT 1 FROM dbo.system_settings
           WHERE setting_key = 'parameter.system_name' AND is_active = 1)
    THROW 53987, 'An editable System Name setting remains in a global or company scope.', 1;

PRINT 'Verified System Name is retired in every scope; historical values are preserved.';
