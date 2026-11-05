SET NOCOUNT ON;
IF EXISTS(SELECT 1 FROM dbo.modules
    WHERE module_code IN ('RECRUITMENT_REQUISITIONS','RECRUITMENT_INTERVIEWS','RECRUITMENT_OFFERS')
    AND supports_approve=0)
    THROW 56902, 'Required recruitment approval capabilities are disabled.', 1;
PRINT 'Recruitment approval capability verification passed.';
