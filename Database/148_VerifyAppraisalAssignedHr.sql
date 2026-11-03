SET NOCOUNT ON;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 56510,'Unexpected database.',1;
IF COL_LENGTH('dbo.appraisals','assigned_hr_employee_id') IS NULL THROW 56511,'Assigned HR column missing.',1;
IF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.appraisals') AND name='assigned_hr_employee_id' AND is_nullable=1 AND system_type_id=127) THROW 56512,'Assigned HR column must be nullable bigint.',1;
IF NOT EXISTS(SELECT 1 FROM sys.foreign_key_columns k JOIN sys.foreign_keys f ON f.object_id=k.constraint_object_id WHERE k.parent_object_id=OBJECT_ID('dbo.appraisals') AND k.parent_column_id=COLUMNPROPERTY(OBJECT_ID('dbo.appraisals'),'assigned_hr_employee_id','ColumnId') AND k.referenced_object_id=OBJECT_ID('dbo.employees') AND f.is_disabled=0 AND f.is_not_trusted=0) THROW 56513,'Assigned HR foreign key missing.',1;
EXEC(N'IF EXISTS(SELECT 1 FROM dbo.appraisals a JOIN dbo.appraisal_cycles c ON c.id=a.appraisal_cycle_id LEFT JOIN dbo.employees e ON e.id=a.assigned_hr_employee_id WHERE a.assigned_hr_employee_id IS NOT NULL AND (e.id IS NULL OR e.company_id<>c.company_id OR a.assigned_hr_employee_id IN(a.employee_id,a.supervisor_id))) THROW 56514,''Invalid assigned HR relationship.'',1;');
SELECT N'Appraisal HR assignment schema verified' AS result;
