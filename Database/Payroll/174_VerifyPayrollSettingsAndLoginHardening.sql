SET NOCOUNT ON;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.users')
               AND name = N'login_failure_locked_until' AND TYPE_NAME(user_type_id) = N'datetimeoffset'
               AND is_nullable = 1)
    THROW 56923, 'The temporary login lock column is missing or invalid.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.PayrollSetup')
               AND name = N'SettingsCompanyId' AND TYPE_NAME(user_type_id) = N'bigint' AND is_nullable = 1)
    THROW 56924, 'The payroll settings company column is missing or invalid.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PayrollSetup')
               AND name = N'IX_PayrollSetup_SettingsCompanyId' AND is_unique = 1
               AND is_disabled = 0 AND has_filter = 0)
    THROW 56925, 'The payroll settings uniqueness constraint is missing or invalid.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N'dbo.PayrollSetup')
               AND name = N'FK_PayrollSetup_companies_SettingsCompanyId'
               AND referenced_object_id = OBJECT_ID(N'dbo.companies') AND is_disabled = 0 AND is_not_trusted = 0)
    THROW 56926, 'The payroll settings company foreign key is missing or invalid.', 1;
