SET XACT_ABORT ON;
IF DB_NAME() <> 'HRMS' OR NOT EXISTS (SELECT 1 FROM dbo.companies WHERE company_code='PERSONAL_DEMO')
    THROW 51000, 'Expected the personal Docker database.', 1;
BEGIN TRANSACTION;
IF COL_LENGTH(N'dbo.LeaveTypes', N'Category') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD Category nvarchar(30) NOT NULL CONSTRAINT DF_PersonalLeaveTypes_Category DEFAULT N'Company';
IF COL_LENGTH(N'dbo.LeaveTypes', N'AccrualMethod') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD AccrualMethod nvarchar(30) NOT NULL CONSTRAINT DF_PersonalLeaveTypes_AccrualMethod DEFAULT N'Upfront';
IF COL_LENGTH(N'dbo.LeaveTypes', N'IsStandardLeave') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD IsStandardLeave bit NOT NULL CONSTRAINT DF_PersonalLeaveTypes_IsStandardLeave DEFAULT 0;
IF COL_LENGTH(N'dbo.LeaveTypes', N'ColorCode') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD ColorCode nvarchar(7) NULL;
IF COL_LENGTH(N'dbo.LeaveTypes', N'IsProrated') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD IsProrated bit NOT NULL CONSTRAINT DF_PersonalLeaveTypes_IsProrated DEFAULT 1;
IF COL_LENGTH(N'dbo.LeaveTypes', N'ProRateRounding') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD ProRateRounding nvarchar(20) NOT NULL CONSTRAINT DF_PersonalLeaveTypes_Rounding DEFAULT N'NearestHalf';
IF COL_LENGTH(N'dbo.LeaveTypes', N'RequiresAttachment') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD RequiresAttachment bit NOT NULL CONSTRAINT DF_PersonalLeaveTypes_Attachment DEFAULT 0;
IF COL_LENGTH(N'dbo.LeaveTypes', N'MinNoticeDays') IS NULL
    ALTER TABLE dbo.LeaveTypes ADD MinNoticeDays int NOT NULL CONSTRAINT DF_PersonalLeaveTypes_Notice DEFAULT 0;
IF OBJECT_ID(N'dbo.ApprovalBackups', N'U') IS NULL
    CREATE TABLE dbo.ApprovalBackups (
        Id int IDENTITY PRIMARY KEY,
        CompanyId bigint NOT NULL REFERENCES dbo.companies(id),
        ApproverUserId bigint NOT NULL REFERENCES dbo.users(id),
        BackupUserId bigint NOT NULL REFERENCES dbo.users(id),
        ValidFrom date NOT NULL,
        ValidUntil date NULL,
        IsActive bit NOT NULL DEFAULT 1,
        Reason nvarchar(max) NULL,
        CreatedAt datetime2 NOT NULL,
        CreatedBy bigint NULL
    );

IF COL_LENGTH(N'dbo.LeaveBalances', N'IsManuallyAdjusted') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD IsManuallyAdjusted bit NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.LeaveBalances', N'AdjustedBy') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD AdjustedBy nvarchar(450) NULL;
IF COL_LENGTH(N'dbo.LeaveBalances', N'AdjustedAt') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD AdjustedAt datetime2 NULL;
IF COL_LENGTH(N'dbo.LeaveBalances', N'AdjustmentRemark') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD AdjustmentRemark nvarchar(500) NULL;
IF COL_LENGTH(N'dbo.LeaveBalances', N'CarriedForwardDays') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD CarriedForwardDays decimal(18,2) NULL;
IF COL_LENGTH(N'dbo.LeaveBalances', N'ForfeitedDays') IS NULL
    ALTER TABLE dbo.LeaveBalances ADD ForfeitedDays decimal(18,2) NULL;

IF OBJECT_ID(N'dbo.LeavePeriods', N'U') IS NULL
    CREATE TABLE dbo.LeavePeriods (
        Id int IDENTITY PRIMARY KEY,
        CompanyId bigint NOT NULL REFERENCES dbo.companies(id),
        Label int NOT NULL,
        StartDate date NOT NULL,
        EndDate date NOT NULL,
        CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        UNIQUE (CompanyId, Label)
    );

IF OBJECT_ID(N'dbo.LeaveYearSettings', N'U') IS NULL
    CREATE TABLE dbo.LeaveYearSettings (
        Id int IDENTITY PRIMARY KEY,
        CompanyId bigint NOT NULL UNIQUE REFERENCES dbo.companies(id),
        StartMonth int NOT NULL,
        StartDay int NOT NULL,
        LabelBy nvarchar(10) NOT NULL,
        UpdatedAt datetime2 NULL,
        UpdatedBy nvarchar(200) NULL
    );

IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE route_slug='company-calendar' AND deleted_at IS NULL)
    INSERT dbo.modules(parent_module_id,module_code,module_name,module_type,route_slug,data_scope,workspace_scope,
        sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at)
    SELECT id,'COMPANY_CALENDAR',N'Company Calendar','PAGE','company-calendar','COMPANY','COMPANY',
        30,1,0,1,1,1,1,0,0,SYSDATETIMEOFFSET()
    FROM dbo.modules WHERE module_code='LEAVE' AND module_type='GROUP' AND deleted_at IS NULL;

IF COL_LENGTH(N'dbo.PublicHolidays', N'BranchId') IS NULL
    ALTER TABLE dbo.PublicHolidays ADD BranchId bigint NULL
        CONSTRAINT FK_PersonalPublicHolidays_Branches REFERENCES dbo.branches(id);

IF COL_LENGTH(N'dbo.PayrollRuns', N'CompanyId') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM dbo.PayrollRuns)
        THROW 51003, 'Existing payroll runs require explicit company assignment.', 1;
    ALTER TABLE dbo.PayrollRuns ADD CompanyId bigint NOT NULL
        CONSTRAINT FK_PersonalPayrollRuns_Companies REFERENCES dbo.companies(id);
END;
IF COL_LENGTH(N'dbo.PayrollRuns', N'HasEditsDuringValidation') IS NULL
    ALTER TABLE dbo.PayrollRuns ADD HasEditsDuringValidation bit NOT NULL
        CONSTRAINT DF_PersonalPayrollRuns_HasEdits DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollRuns', N'ValidationNotes') IS NULL
    ALTER TABLE dbo.PayrollRuns ADD ValidationNotes nvarchar(max) NULL;

IF COL_LENGTH(N'dbo.DepartmentShifts', N'IsDefault') IS NULL
    ALTER TABLE dbo.DepartmentShifts ADD IsDefault bit NOT NULL
        CONSTRAINT DF_PersonalDepartmentShifts_IsDefault DEFAULT 0;

-- The employee dashboard looks for active certificates after the profile is linked.
IF COL_LENGTH(N'dbo.course_certificates', N'superseded_at') IS NULL
    ALTER TABLE dbo.course_certificates ADD superseded_at datetimeoffset NULL;

-- Feedback requires an active employee in the current company. Link only the sample account.
UPDATE u SET employee_id=e.id
FROM dbo.users u
JOIN dbo.employees e ON e.employee_no IN ('DEMO-001','DEMO-1') AND e.full_name=N'Alex Example'
    AND e.is_active=1 AND e.deleted_at IS NULL
JOIN dbo.companies c ON c.id=e.company_id AND c.company_code='PERSONAL_DEMO'
WHERE u.email='developer@hrms.example.invalid' AND u.employee_id IS NULL
    AND u.is_active=1 AND u.deleted_at IS NULL
    AND NOT EXISTS (SELECT 1 FROM dbo.users assigned WHERE assigned.employee_id=e.id);

INSERT dbo.modules (
    module_code,module_name,parent_module_id,sort_order,is_active,module_type,route_slug,icon_key,
    supports_create,supports_edit,supports_delete,supports_approve,supports_export,
    is_sensitive,is_system,workspace_scope,data_scope,created_at
)
SELECT page.code,page.name,parent.id,page.sort_order,1,'PAGE',page.slug,page.icon,
    0,page.can_edit,0,0,0,1,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET()
FROM (VALUES
    ('EMPLOYEE_AUDIT_TRAIL',N'Audit Trail','EMPLOYEE',990,'employee-audit-trail','history',0),
    ('PAYROLL_SETUP',N'Payroll Setup','PAYROLL',90,'payroll-setup','settings',1)
) page(code,name,parent_code,sort_order,slug,icon,can_edit)
JOIN dbo.modules parent ON parent.module_code=page.parent_code
    AND parent.module_type='GROUP' AND parent.is_active=1 AND parent.deleted_at IS NULL
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.modules existing WHERE existing.module_code=page.code OR existing.route_slug=page.slug
);

IF COL_LENGTH(N'dbo.PayrollSetup', N'SocsoCalculationMode') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD SocsoCalculationMode nvarchar(20) NOT NULL DEFAULT N'Formula';
IF COL_LENGTH(N'dbo.PayrollSetup', N'EisCalculationMode') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD EisCalculationMode nvarchar(20) NOT NULL DEFAULT N'Formula';
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusEnabled') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusEnabled bit NOT NULL DEFAULT 1;
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusCalculationMethod') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusCalculationMethod nvarchar(30) NOT NULL DEFAULT N'MonthsOfSalary';
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusDefaultAmount') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusDefaultAmount decimal(18,2) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusPercentage') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusPercentage decimal(18,4) NOT NULL DEFAULT 0;
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusSalaryMonths') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusSalaryMonths decimal(18,4) NOT NULL DEFAULT 1;
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusProrateForIncompleteYear') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusProrateForIncompleteYear bit NOT NULL DEFAULT 1;
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusMinimumServiceMonths') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusMinimumServiceMonths int NOT NULL DEFAULT 3;
IF COL_LENGTH(N'dbo.PayrollSetup', N'BonusRequireApproval') IS NULL
    ALTER TABLE dbo.PayrollSetup ADD BonusRequireApproval bit NOT NULL DEFAULT 1;

-- My Profile uses a separate self-service permission for the Skills section.
IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code='MY_SKILLS' OR route_slug='my-skills')
    INSERT dbo.modules(parent_module_id,module_code,module_name,module_type,route_slug,data_scope,workspace_scope,
        sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at)
    SELECT parent_module_id,'MY_SKILLS',N'Skills & Competencies','PAGE','my-skills','SELF','COMPANY',
        sort_order + 10,1,0,0,0,0,0,0,0,SYSDATETIMEOFFSET()
    FROM dbo.modules WHERE module_code='MY_DOCUMENTS' AND module_type='PAGE' AND is_active=1 AND deleted_at IS NULL;

IF OBJECT_ID(N'dbo.LeaveApprovalBalanceSnapshots', N'U') IS NULL
    CREATE TABLE dbo.LeaveApprovalBalanceSnapshots (
        LeaveApplicationId int NOT NULL PRIMARY KEY REFERENCES dbo.LeaveApplications(Id) ON DELETE CASCADE,
        IsPaid bit NOT NULL,
        DeductionsJson nvarchar(max) NOT NULL
    );

-- Preserve existing role grants while moving legacy setup pages to the current handlers.
UPDATE m SET route_slug = page.slug, updated_at = SYSDATETIMEOFFSET()
FROM dbo.modules m
JOIN (VALUES ('leave-types','leave-setup'),('leave-entitlement-balance','employee-leave-balances'))
    page(old_slug,slug) ON m.route_slug=page.old_slug
WHERE m.module_type='PAGE' AND m.deleted_at IS NULL
    AND NOT EXISTS (SELECT 1 FROM dbo.modules existing WHERE existing.route_slug=page.slug);

INSERT dbo.modules (
    parent_module_id,module_code,module_name,module_type,route_slug,data_scope,workspace_scope,
    sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at
)
SELECT parent.id,page.code,page.name,'PAGE',page.slug,'COMPANY','COMPANY',
    page.sort_order,1,page.is_sensitive,0,0,page.can_edit,0,0,0,SYSDATETIMEOFFSET()
FROM (VALUES
    ('FISCAL_YEAR_SETUP',N'Leave Year','fiscal-year-setup',92,0,1),
    ('LEAVE_SETUP_AUDIT',N'Audit Trail','leave-setup-audit',990,1,0)
) page(code,name,slug,sort_order,is_sensitive,can_edit)
JOIN dbo.modules parent ON parent.module_code='LEAVE' AND parent.module_type='GROUP'
    AND parent.is_active=1 AND parent.deleted_at IS NULL
WHERE NOT EXISTS (SELECT 1 FROM dbo.modules existing WHERE existing.module_code=page.code OR existing.route_slug=page.slug);

INSERT dbo.module_actions(module_id,action_code,label,sort_order,is_active,created_at)
SELECT m.id,a.code,a.label,10,1,SYSDATETIMEOFFSET()
FROM (VALUES ('leave-setup','leave.leave_types',N'Manage leave types'),
             ('employee-leave-balances','leave.emp_leave_bal',N'Manage employee leave balances')) a(slug,code,label)
JOIN dbo.modules m ON m.route_slug=a.slug AND m.deleted_at IS NULL
WHERE NOT EXISTS (SELECT 1 FROM dbo.module_actions existing
    WHERE existing.module_id=m.id AND existing.action_code=a.code AND existing.deleted_at IS NULL);

-- The audit writer and viewer use these canonical IDs.
DECLARE @auditType bigint = (SELECT id FROM dbo.reference_types WHERE type_code='AUDIT_ACTION_TYPE');
IF @auditType IS NULL THROW 51001, 'The audit reference type is missing.', 1;
DECLARE @canonical TABLE (id bigint, code varchar(100));
INSERT @canonical VALUES (158,'CREATE'),(159,'UPDATE'),(160,'DELETE'),(161,'VIEW'),(162,'LOGIN');
IF EXISTS (
    SELECT 1 FROM dbo.reference_values v JOIN @canonical c ON c.id=v.id
    WHERE v.reference_type_id<>@auditType OR v.value_code<>c.code OR v.company_id IS NOT NULL
) THROW 51002, 'A reserved audit ID is already in use.', 1;
UPDATE v SET id=c.id
FROM dbo.reference_values v JOIN @canonical c ON c.code=v.value_code
WHERE v.reference_type_id=@auditType AND v.company_id IS NULL AND v.id<>c.id;
COMMIT;
