SET NOCOUNT ON;
IF COL_LENGTH('dbo.password_reset_tokens','created_at') IS NULL OR COL_LENGTH('dbo.password_reset_tokens','updated_at') IS NULL OR COL_LENGTH('dbo.password_reset_tokens','deleted_at') IS NULL
 THROW 55265,'Password setup token audit columns missing.',1;
PRINT 'Recruitment welcome password setup schema verified.';
