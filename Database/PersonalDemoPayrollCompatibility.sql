SET XACT_ABORT ON;
IF DB_NAME() <> 'HRMS' OR NOT EXISTS (SELECT 1 FROM dbo.companies WHERE company_code='PERSONAL_DEMO')
    THROW 51000, 'Expected the personal Docker database.', 1;

BEGIN TRANSACTION;

IF COL_LENGTH(N'dbo.employee_salary_history', N'remarks') IS NULL
    ALTER TABLE dbo.employee_salary_history ADD remarks nvarchar(max) NULL;

-- The payroll models use bigint employee IDs, including when materializing saved rows.
IF COL_LENGTH(N'dbo.PayrollItems', N'EmployeeId') = 4
    ALTER TABLE dbo.PayrollItems ALTER COLUMN EmployeeId bigint NOT NULL;

IF COL_LENGTH(N'dbo.PayrollErrorReports', N'EmployeeId') = 4
BEGIN
    DROP INDEX IF EXISTS IX_PayrollErrorReports_Run_Employee_Status ON dbo.PayrollErrorReports;
    ALTER TABLE dbo.PayrollErrorReports ALTER COLUMN EmployeeId bigint NOT NULL;
    CREATE INDEX IX_PayrollErrorReports_Run_Employee_Status
        ON dbo.PayrollErrorReports (PayrollRunId, EmployeeId, Status);
END;

IF COL_LENGTH(N'dbo.Payslips', N'EmployeeID') = 4
BEGIN
    DROP INDEX IF EXISTS IX_Payslips_EmployeeID ON dbo.Payslips;
    ALTER TABLE dbo.Payslips ALTER COLUMN EmployeeID bigint NULL;
    CREATE INDEX IX_Payslips_EmployeeID ON dbo.Payslips (EmployeeID);
END;

IF COL_LENGTH(N'dbo.PayrollItems', N'TaxableAllowance') IS NULL
    ALTER TABLE dbo.PayrollItems ADD TaxableAllowance decimal(18,2) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollItems', N'NonTaxableAllowance') IS NULL
    ALTER TABLE dbo.PayrollItems ADD NonTaxableAllowance decimal(18,2) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollItems', N'TaxableDeductions') IS NULL
    ALTER TABLE dbo.PayrollItems ADD TaxableDeductions decimal(18,2) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollItems', N'NonTaxableDeductions') IS NULL
    ALTER TABLE dbo.PayrollItems ADD NonTaxableDeductions decimal(18,2) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollItems', N'TaxablePay') IS NULL
    ALTER TABLE dbo.PayrollItems ADD TaxablePay decimal(18,2) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollItems', N'EmployeeConfirmed') IS NULL
    ALTER TABLE dbo.PayrollItems ADD EmployeeConfirmed bit NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollItems', N'EmployeeConfirmedAt') IS NULL
    ALTER TABLE dbo.PayrollItems ADD EmployeeConfirmedAt datetime2 NULL;
IF COL_LENGTH(N'dbo.PayrollItems', N'IsExcluded') IS NULL
    ALTER TABLE dbo.PayrollItems ADD IsExcluded bit NOT NULL DEFAULT 0;

IF COL_LENGTH(N'dbo.Payslips', N'TaxableAllowance') IS NULL
    ALTER TABLE dbo.Payslips ADD TaxableAllowance decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.Payslips', N'NonTaxableAllowance') IS NULL
    ALTER TABLE dbo.Payslips ADD NonTaxableAllowance decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.Payslips', N'TaxableDeductions') IS NULL
    ALTER TABLE dbo.Payslips ADD TaxableDeductions decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.Payslips', N'NonTaxableDeductions') IS NULL
    ALTER TABLE dbo.Payslips ADD NonTaxableDeductions decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.Payslips', N'TaxablePay') IS NULL
    ALTER TABLE dbo.Payslips ADD TaxablePay decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.Payslips', N'OtherDeductions') IS NULL
    ALTER TABLE dbo.Payslips ADD OtherDeductions decimal(18,2) NULL;

IF COL_LENGTH(N'dbo.EmployeeDeduction', N'IsTaxable') IS NULL
    ALTER TABLE dbo.EmployeeDeduction ADD IsTaxable bit NOT NULL DEFAULT 0;

IF COL_LENGTH(N'dbo.EmployeeOvertimePay', N'DecidedAt') IS NULL
    ALTER TABLE dbo.EmployeeOvertimePay ADD DecidedAt datetime2 NULL;
IF COL_LENGTH(N'dbo.EmployeeOvertimePay', N'DecidedBy') IS NULL
    ALTER TABLE dbo.EmployeeOvertimePay ADD DecidedBy bigint NULL;
IF COL_LENGTH(N'dbo.EmployeeOvertimePay', N'Comment') IS NULL
    ALTER TABLE dbo.EmployeeOvertimePay ADD Comment nvarchar(max) NULL;

IF COL_LENGTH(N'dbo.ClaimApplications', N'ReceiptFileName') IS NULL
    ALTER TABLE dbo.ClaimApplications ADD ReceiptFileName nvarchar(500) NULL;

IF OBJECT_ID(N'dbo.PayrollAuditLogs', N'U') IS NULL
    CREATE TABLE dbo.PayrollAuditLogs (
        Id int IDENTITY PRIMARY KEY,
        PayrollRunId int NOT NULL,
        EmployeeId int NOT NULL,
        EmployeeName nvarchar(max) NOT NULL,
        FieldName nvarchar(max) NOT NULL,
        OldValue decimal(18,2) NOT NULL,
        NewValue decimal(18,2) NOT NULL,
        ModifiedBy nvarchar(max) NOT NULL,
        ModifiedAt datetime2 NOT NULL
    );

IF OBJECT_ID(N'dbo.ClaimAttachments', N'U') IS NULL
    CREATE TABLE dbo.ClaimAttachments (
        Id bigint IDENTITY PRIMARY KEY,
        ClaimApplicationId int NOT NULL UNIQUE REFERENCES dbo.ClaimApplications(Id) ON DELETE CASCADE,
        FileName nvarchar(200) NOT NULL,
        ContentType nvarchar(100) NOT NULL,
        FileExtension nvarchar(20) NOT NULL,
        FileData varbinary(max) NOT NULL,
        UploadedAt datetime2 NOT NULL
    );

-- Reuse legacy menu IDs so existing company permission records still apply.
UPDATE m
SET route_slug = page.slug, module_name = page.name, updated_at = SYSDATETIMEOFFSET()
FROM dbo.modules m
JOIN (VALUES
    ('payroll-processing','payroll-run',N'Payroll Run'),
    ('my-payroll-history','my-payroll',N'Payroll Review')
) page(old_slug,slug,name) ON m.route_slug=page.old_slug
WHERE m.module_type='PAGE' AND m.deleted_at IS NULL
    AND NOT EXISTS (SELECT 1 FROM dbo.modules existing WHERE existing.route_slug=page.slug);

INSERT dbo.modules (
    module_code,module_name,parent_module_id,sort_order,is_active,module_type,route_slug,icon_key,
    supports_create,supports_edit,supports_delete,supports_approve,supports_export,
    is_sensitive,is_system,workspace_scope,data_scope,created_at
)
SELECT page.code,page.name,parent.id,page.sort_order,1,'PAGE',page.slug,page.icon,
    page.can_create,0,0,page.can_approve,0,page.is_sensitive,0,'COMPANY',page.data_scope,SYSDATETIMEOFFSET()
FROM (VALUES
    ('MY_CLAIMS',N'My Claims','my-claims','receipt',80,1,0,0,'SELF'),
    ('OVERTIME_CLAIM',N'My Overtime Claims','overtime-claim','clock',81,1,0,0,'SELF'),
    ('CLAIM_APPROVAL',N'Claim & OT Approvals','claim-approval','check',82,0,1,1,'COMPANY'),
    ('PAYROLL_AUDIT',N'Audit Trail','payroll-audit','history',990,0,0,1,'COMPANY')
) page(code,name,slug,icon,sort_order,can_create,can_approve,is_sensitive,data_scope)
JOIN dbo.modules parent ON parent.module_code='PAYROLL' AND parent.module_type='GROUP'
    AND parent.is_active=1 AND parent.deleted_at IS NULL
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.modules existing WHERE existing.module_code=page.code OR existing.route_slug=page.slug
);

-- Company payroll pages contain employee financial data. Employee and Manager roles
-- receive no default grants here. Existing custom grants and explicit denials are retained.
DECLARE @company bigint = (SELECT id FROM dbo.companies WHERE company_code='PERSONAL_DEMO');
DECLARE @payroll bigint = (SELECT id FROM dbo.modules WHERE module_code='PAYROLL'
    AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL);

INSERT dbo.modules (
    module_code,module_name,parent_module_id,sort_order,is_active,module_type,route_slug,icon_key,
    supports_create,supports_edit,supports_delete,supports_approve,supports_export,
    is_sensitive,is_system,workspace_scope,data_scope,created_at
)
SELECT page.code,page.name,@payroll,page.position,1,'PAGE',page.slug,page.icon,
    page.can_create,page.can_edit,0,page.can_approve,0,1,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET()
FROM (VALUES
    ('PCB_PROFILES',N'PCB Profiles','pcb-profiles','users',91,0,1,0),
    ('PCB_CLAIMS',N'PCB Claims','pcb-claims','receipt',92,0,0,1),
    ('BONUS',N'Bonus Assignment','bonus','wallet',93,1,0,1)
) page(code,name,slug,icon,position,can_create,can_edit,can_approve)
WHERE @payroll IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM dbo.modules existing WHERE existing.module_code=page.code OR existing.route_slug=page.slug
);

IF @payroll IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='PERSONAL_PAYROLL_EXTRA_ROLES_V1'
)
BEGIN
    INSERT dbo.role_module_permissions (
        company_id,role_id,module_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive
    )
    SELECT @company,r.id,m.id,1,
        CASE WHEN m.route_slug='bonus' THEN 1 ELSE 0 END,
        CASE WHEN m.route_slug='pcb-profiles' AND r.role_code IN ('SUPER_ADMIN','HR_MANAGER') THEN 1 ELSE 0 END,
        0,
        CASE WHEN m.route_slug IN ('pcb-claims','bonus') AND r.role_code IN ('SUPER_ADMIN','HR_MANAGER') THEN 1 ELSE 0 END,
        0,1
    FROM dbo.roles r
    CROSS JOIN dbo.modules m
    WHERE r.role_code IN ('SYSTEM_DEVELOPER','SUPER_ADMIN','HR_MANAGER') AND r.is_active=1 AND r.deleted_at IS NULL
        AND m.route_slug IN ('pcb-profiles','pcb-claims','bonus') AND m.parent_module_id=@payroll
        AND m.is_active=1 AND m.deleted_at IS NULL
        AND NOT EXISTS (
            SELECT 1 FROM dbo.role_module_permissions p WHERE p.role_id=r.id AND p.module_id=m.id AND p.company_id=@company
        );

    INSERT dbo.hrms_setup_versions(version_key) VALUES ('PERSONAL_PAYROLL_EXTRA_ROLES_V1');
END;

COMMIT;
