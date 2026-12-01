SET NOCOUNT ON;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.PayrollSetup') AND name IN('EpfEmployeeRateAge60Plus','EpfEmployerRateAge60Plus')
 AND TYPE_NAME(user_type_id)='decimal' AND precision=18 AND scale=6 AND is_nullable=0)<>2
 THROW 56243,'EPF age-60 schema is incomplete or has incompatible column types.',1;
PRINT 'EPF age-60 settings schema verified.';
