SET NOCOUNT ON;
IF OBJECT_ID('dbo.employee_education','U') IS NULL OR OBJECT_ID('dbo.employee_employment_history','U') IS NULL
 THROW 54400,'Employee education or employment history table is missing.',1;
IF COL_LENGTH('dbo.applicant_personal_details','work_pass_expiry_date') IS NULL OR COL_LENGTH('dbo.applicant_statutory_info','encrypted_eis_no') IS NULL
 THROW 54401,'Applicant completeness columns are missing.',1;
IF EXISTS(SELECT 1 FROM dbo.job_applications a JOIN dbo.employees e ON e.id=a.converted_employee_id WHERE a.applied_company_id<>e.company_id)
 THROW 54402,'Converted employee is outside the application company.',1;
IF EXISTS(SELECT converted_employee_id FROM dbo.job_applications WHERE converted_employee_id IS NOT NULL GROUP BY converted_employee_id HAVING COUNT(*)>1)
 THROW 54403,'Employee is linked to more than one converted application.',1;
PRINT 'Recruitment conversion schema and company links verified.';
GO
