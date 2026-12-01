-- =====================================================================
-- 121_RetireEmployeeSalaryTable.sql
-- Payroll now reads the basic salary from dbo.employee_salary_history (the salary entered when an
-- employee is created, shown on Employee List). The separate dbo.EmployeeSalary table is retired.
--
--  1. Copies any salary that exists ONLY in dbo.EmployeeSalary into employee_salary_history, so no
--     employee loses their payroll salary. Employees that already have a history row are not touched.
--  2. Renames dbo.EmployeeSalary to dbo.EmployeeSalary_retired. Nothing is deleted; drop it yourself
--     once you are satisfied (DROP TABLE dbo.EmployeeSalary_retired;).
-- Idempotent: safe to run more than once. Run BEFORE deploying the matching code if the old table
-- holds salaries, and check the result sets at the end.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Dynamic compilation is required for repeat runs after the legacy table was renamed.
IF OBJECT_ID(N'dbo.EmployeeSalary',N'U') IS NOT NULL
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    EXEC sys.sp_executesql N'IF OBJECT_ID(N''dbo.EmployeeSalary'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.employee_salary_history'', N''U'') IS NOT NULL
BEGIN
    INSERT dbo.employee_salary_history
        (id, employee_id, effective_from, effective_to, basic_salary, salary_type_id, currency_code, created_at)
    SELECT NEXT VALUE FOR dbo.seq_employee_salary_history,
           s.EmployeeID, CAST(s.EffectiveFrom AS date), CAST(s.EffectiveTo AS date), s.BasicSalary,
           st.id, ''MYR'', SYSDATETIMEOFFSET()
    FROM dbo.EmployeeSalary s
    JOIN dbo.employees e ON e.id = s.EmployeeID
    OUTER APPLY (SELECT TOP (1) v.id
                 FROM dbo.reference_values v
                 JOIN dbo.reference_types t ON t.id = v.reference_type_id
                 WHERE t.type_code = ''SALARY_TYPE'' AND v.value_code = ''MONTHLY''
                   AND v.is_active = 1 AND v.deleted_at IS NULL
                   AND (v.company_id IS NULL OR v.company_id = e.company_id)
                 ORDER BY v.company_id DESC) st
    WHERE s.IsActive = 1 AND s.BasicSalary > 0 AND st.id IS NOT NULL
      AND NOT EXISTS (SELECT 1 FROM dbo.employee_salary_history h WHERE h.employee_id = s.EmployeeID);
END;

-- Anyone whose old salary could not be copied (no MONTHLY salary type configured): must be empty.
IF OBJECT_ID(N''dbo.EmployeeSalary'', N''U'') IS NOT NULL
    SELECT s.EmployeeID, s.BasicSalary, s.EffectiveFrom AS NotCopied
    FROM dbo.EmployeeSalary s
    WHERE s.IsActive = 1 AND s.BasicSalary > 0
      AND NOT EXISTS (SELECT 1 FROM dbo.employee_salary_history h WHERE h.employee_id = s.EmployeeID);

IF OBJECT_ID(N''dbo.EmployeeSalary'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM dbo.EmployeeSalary s
                   WHERE s.IsActive = 1 AND s.BasicSalary > 0
                     AND NOT EXISTS (SELECT 1 FROM dbo.employee_salary_history h WHERE h.employee_id = s.EmployeeID))
   AND OBJECT_ID(N''dbo.EmployeeSalary_retired'', N''U'') IS NULL
    EXEC sp_rename N''dbo.EmployeeSalary'', N''EmployeeSalary_retired'';';
    COMMIT TRANSACTION;
END;
GO
