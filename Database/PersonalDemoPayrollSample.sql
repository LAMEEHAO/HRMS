-- Opt-in fixture for the fictional Docker company. The 2090 table is synthetic
-- and must never be used for actual tax withholding or copied to real tax years.
SET XACT_ABORT ON;
DECLARE @company bigint = (SELECT id FROM dbo.companies WHERE company_code='PERSONAL_DEMO');
IF DB_NAME() <> 'HRMS' OR @company IS NULL
    OR EXISTS (SELECT 1 FROM dbo.companies WHERE id<>@company AND deleted_at IS NULL)
    THROW 51000, 'Expected an isolated personal demo database.', 1;

BEGIN TRANSACTION;

DECLARE @start date = '20900101', @end date = '20900131';
DECLARE @marker nvarchar(100) = N'Synthetic Docker payroll test';
DECLARE @monthly bigint = (
    SELECT v.id FROM dbo.reference_values v
    JOIN dbo.reference_types t ON t.id=v.reference_type_id
    WHERE t.type_code='SALARY_TYPE' AND v.value_code='MONTHLY'
        AND v.company_id IS NULL AND v.is_active=1 AND v.deleted_at IS NULL
);
DECLARE @fixture TABLE (employee_id bigint PRIMARY KEY, salary decimal(18,2));
INSERT @fixture
SELECT id, CASE WHEN full_name=N'Alex Example' THEN 3200 ELSE 6500 END
FROM dbo.employees
WHERE company_id=@company AND deleted_at IS NULL AND is_active=1
    AND ((employee_no IN ('DEMO-001','DEMO-1') AND full_name=N'Alex Example')
        OR (employee_no IN ('DEMO-002','DEMO-2') AND full_name=N'Jordan Sample'));
IF @monthly IS NULL OR (SELECT COUNT(*) FROM @fixture)<>2
    THROW 51001, 'Expected the two fictional employees and monthly salary type.', 1;
IF EXISTS (SELECT 1 FROM dbo.employee_salary_history s JOIN dbo.employees e ON e.id=s.employee_id
    WHERE e.company_id=@company AND s.basic_salary>0 AND s.effective_from<=@end
        AND (s.effective_to IS NULL OR s.effective_to>=@start)
        AND (s.remarks IS NULL OR s.remarks<>@marker))
    THROW 51002, 'Existing salary data overlaps the synthetic period.', 1;

INSERT dbo.employee_salary_history (id,employee_id,effective_from,effective_to,basic_salary,salary_type_id,currency_code,created_at,remarks)
SELECT NEXT VALUE FOR dbo.seq_employee_salary_history,f.employee_id,@start,@end,f.salary,@monthly,'MYR',SYSDATETIMEOFFSET(),@marker
FROM @fixture f
WHERE NOT EXISTS (SELECT 1 FROM dbo.employee_salary_history s
    WHERE s.employee_id=f.employee_id AND s.effective_from=@start AND s.remarks=@marker);

IF NOT EXISTS (SELECT 1 FROM dbo.PayrollSetup WHERE SettingsCompanyId=@company)
    INSERT dbo.PayrollSetup (SettingsCompanyId,UnpaidLeaveBasis,LastUpdatedBy)
    VALUES (@company,N'StatutoryIncompleteMonth',@marker);
DECLARE @setup int = (SELECT Id FROM dbo.PayrollSetup WHERE SettingsCompanyId=@company);

IF NOT EXISTS (SELECT 1 FROM dbo.PcbTaxYears WHERE TaxYear=2090)
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.PcbTaxBrackets WHERE TaxYear=2090)
        OR EXISTS (SELECT 1 FROM dbo.PcbTaxReliefs WHERE TaxYear=2090)
        THROW 51003, 'Existing PCB bands or reliefs already use the synthetic tax year.', 1;

    INSERT dbo.PcbTaxYears(TaxYear,IsVerified,VerifiedBy,VerifiedAt,CreatedAt,CreatedBy)
    VALUES (2090,1,@marker,SYSUTCDATETIME(),SYSUTCDATETIME(),@marker);
    INSERT dbo.PcbTaxBrackets(PayrollSetupId,TaxYear,BracketOrder,LowerLimit,UpperLimit,TaxRate,BaseTaxCategory1And3,BaseTaxCategory2,IsActive)
    VALUES (@setup,2090,1,0,50000,0.05,0,0,1),
           (@setup,2090,2,50000,999999999,0.15,2500,2500,1);
    INSERT dbo.PcbTaxReliefs(TaxYear,Code,Name,Kind,AnnualLimit,IsPerUnit,SortOrder,IsActive,Notes)
    VALUES (2090,N'DEMO_ONLY',N'Synthetic training relief',N'Optional',100,0,1,1,@marker);
END
ELSE IF NOT EXISTS (SELECT 1 FROM dbo.PcbTaxYears WHERE TaxYear=2090 AND CreatedBy=@marker)
    THROW 51004, 'The synthetic tax year is already in use.', 1;

COMMIT;
