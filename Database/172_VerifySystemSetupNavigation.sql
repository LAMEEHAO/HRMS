SET NOCOUNT ON;
IF EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='IT_SETUP' AND module_name<>N'Platform Administration') THROW 56914,'Platform heading mismatch.',1;
IF EXISTS(SELECT 1 FROM dbo.modules m LEFT JOIN dbo.modules p ON p.id=m.parent_module_id
 WHERE m.module_code IN ('COMPANY_ACCESS_RIGHT_SETUP','COMPANY_USER_ACCESS_GROUP_SETUP','COMPANY_COMPANY_ACCESS_SETUP') AND (p.module_code IS NULL OR p.module_code<>'SYSTEM_COMPANY_ADMIN')) THROW 56915,'Company navigation mismatch.',1;
IF EXISTS(SELECT 1 FROM dbo.modules m LEFT JOIN dbo.modules p ON p.id=m.parent_module_id
 WHERE m.module_code IN ('SYSTEM_PARAMETER_GLOBAL','SYSTEM_PARAMETER_COMPANY','EMAIL_TEMPLATES','EMAIL_TEMPLATES_COMPANY') AND (p.module_code IS NULL OR p.module_code<>'SYSTEM_CONFIGURATION')) THROW 56916,'Configuration navigation mismatch.',1;
PRINT 'System Setup navigation verified.';
