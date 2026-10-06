SET NOCOUNT ON;
IF OBJECT_DEFINITION(OBJECT_ID('dbo.sp_next_hrms_business_number')) NOT LIKE '%REQUISITION_NO%' THROW 55262,'Hiring request numbering is unavailable.',1;
IF COL_LENGTH('dbo.application_interviewers','deleted_at') IS NULL OR COL_LENGTH('dbo.application_interviewers','row_version') IS NULL THROW 55263,'Interview participant audit columns are unavailable.',1;
PRINT 'Hiring-request numbering and participant audit columns verified.';
