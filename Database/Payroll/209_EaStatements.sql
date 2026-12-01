-- =====================================================================
-- 209_EaStatements.sql
-- EA form (C.P.8A) generation, review and issue.
--   * dbo.EaStatements        one row per employee, tax year and version (every box of the form)
--   * dbo.EaStatementAudits   generation / edit / confirm / issue history
--   * dbo.EaEmployerSettings  employer TIN, E number and officer printed on every form
--   * modules: payroll-ea-form (HR review and approval) and my-ea-form (employee download)
-- Idempotent: safe to run more than once. Never deletes data.
-- =====================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.EaStatements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EaStatements
    (
        Id                  BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EaStatements PRIMARY KEY,
        CompanyId           BIGINT        NOT NULL,
        EmployeeId          BIGINT        NOT NULL,
        TaxYear             INT           NOT NULL,
        Version             INT           NOT NULL CONSTRAINT DF_EaStatements_Version DEFAULT (1),
        SerialNo            NVARCHAR(40)  NOT NULL CONSTRAINT DF_EaStatements_SerialNo DEFAULT (N''),
        Status              NVARCHAR(20)  NOT NULL CONSTRAINT DF_EaStatements_Status DEFAULT (N'Draft'),

        -- A. particulars of employee (identity and statutory numbers are encrypted)
        EmployeeName        NVARCHAR(200) NOT NULL CONSTRAINT DF_EaStatements_EmployeeName DEFAULT (N''),
        JobDesignation      NVARCHAR(200) NULL,
        StaffNo             NVARCHAR(60)  NULL,
        EncIcNo             VARBINARY(MAX) NULL,
        EncPassportNo       VARBINARY(MAX) NULL,
        EncEpfNo            VARBINARY(MAX) NULL,
        EncSocsoNo          VARBINARY(MAX) NULL,
        EncEmployeeTin      VARBINARY(MAX) NULL,
        ChildrenQualified   INT           NOT NULL CONSTRAINT DF_EaStatements_Children DEFAULT (0),
        EmploymentStart     DATE          NULL,
        EmploymentEnd       DATE          NULL,

        -- B. employment income, benefits and living accommodation
        B1aSalary           DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B1a DEFAULT (0),
        B1bBonus            DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B1b DEFAULT (0),
        B1cAllowances       DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B1c DEFAULT (0),
        B1cDetails          NVARCHAR(1000) NULL,
        B1dTaxBorne         DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B1d DEFAULT (0),
        B1eEsos             DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B1e DEFAULT (0),
        B1fGratuity         DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B1f DEFAULT (0),
        B1fPeriod           NVARCHAR(200) NULL,
        B2Arrears           DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B2 DEFAULT (0),
        B2Type              NVARCHAR(500) NULL,
        B3BenefitsInKind    DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B3 DEFAULT (0),
        B3Details           NVARCHAR(1000) NULL,
        B4Accommodation     DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B4 DEFAULT (0),
        B4Address           NVARCHAR(500) NULL,
        B5Refund            DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B5 DEFAULT (0),
        B6Compensation      DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_B6 DEFAULT (0),

        -- C. pension and others
        C1Pension           DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_C1 DEFAULT (0),
        C2Annuities         DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_C2 DEFAULT (0),

        -- D. total deduction
        D1Mtd               DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D1 DEFAULT (0),
        D2Cp38              DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D2 DEFAULT (0),
        D3Zakat             DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D3 DEFAULT (0),
        D4Donations         DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D4 DEFAULT (0),
        D5aTp1Relief        DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D5a DEFAULT (0),
        D5bTp1Zakat         DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D5b DEFAULT (0),
        D6ChildRelief       DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_D6 DEFAULT (0),

        -- E. employee contributions
        E1FundName          NVARCHAR(200) NULL,
        E1Epf               DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_E1 DEFAULT (0),
        E2Socso             DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_E2 DEFAULT (0),

        -- F. tax exempt
        FExempt             DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_F DEFAULT (0),

        -- employer block
        EmployerName        NVARCHAR(200) NOT NULL CONSTRAINT DF_EaStatements_EmployerName DEFAULT (N''),
        EmployerAddress     NVARCHAR(500) NULL,
        EmployerPhone       NVARCHAR(60)  NULL,
        EmployerTin         NVARCHAR(60)  NULL,
        EmployerENo         NVARCHAR(60)  NULL,
        OfficerName         NVARCHAR(200) NULL,
        OfficerDesignation  NVARCHAR(200) NULL,
        LhdnBranch          NVARCHAR(100) NULL,

        -- generation, review and issue tracking
        AutoSnapshotJson    NVARCHAR(MAX) NULL,
        SourceHash          NVARCHAR(100) NULL,
        SourceChanged       BIT           NOT NULL CONSTRAINT DF_EaStatements_SourceChanged DEFAULT (0),
        EditedFields        NVARCHAR(2000) NULL,
        GenerationNotes     NVARCHAR(MAX) NULL,
        RefTaxablePay       DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_RefTaxable DEFAULT (0),
        RefPcbHistory       DECIMAL(18,2) NOT NULL CONSTRAINT DF_EaStatements_RefPcb DEFAULT (0),
        PayrollMonths       INT           NOT NULL CONSTRAINT DF_EaStatements_Months DEFAULT (0),
        GeneratedAt         DATETIME2     NOT NULL CONSTRAINT DF_EaStatements_GeneratedAt DEFAULT (SYSDATETIME()),
        GeneratedBy         NVARCHAR(200) NULL,
        LastEditedAt        DATETIME2     NULL,
        LastEditedBy        NVARCHAR(200) NULL,
        VerifiedAt          DATETIME2     NULL,
        VerifiedBy          NVARCHAR(200) NULL,
        IssuedAt            DATETIME2     NULL,
        IssuedBy            NVARCHAR(200) NULL,

        CONSTRAINT CK_EaStatements_Status CHECK (Status IN (N'Draft', N'Confirmed', N'Issued', N'Superseded'))
    );

    CREATE UNIQUE INDEX UX_EaStatements_Employee_Year_Version
        ON dbo.EaStatements (CompanyId, EmployeeId, TaxYear, Version);
    CREATE INDEX IX_EaStatements_Company_Year_Status
        ON dbo.EaStatements (CompanyId, TaxYear, Status);
    CREATE INDEX IX_EaStatements_Employee_Status
        ON dbo.EaStatements (EmployeeId, Status);
END;
GO

IF OBJECT_ID(N'dbo.EaStatementAudits', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EaStatementAudits
    (
        Id          BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EaStatementAudits PRIMARY KEY,
        StatementId BIGINT        NOT NULL,
        Action      NVARCHAR(30)  NOT NULL,
        FieldKey    NVARCHAR(60)  NULL,
        FieldLabel  NVARCHAR(150) NULL,
        OldValue    NVARCHAR(1000) NULL,
        NewValue    NVARCHAR(1000) NULL,
        Reason      NVARCHAR(500) NULL,
        ChangedBy   NVARCHAR(200) NOT NULL,
        ChangedAt   DATETIME2     NOT NULL CONSTRAINT DF_EaStatementAudits_ChangedAt DEFAULT (SYSDATETIME()),
        CONSTRAINT FK_EaStatementAudits_Statement FOREIGN KEY (StatementId)
            REFERENCES dbo.EaStatements (Id) ON DELETE CASCADE
    );

    CREATE INDEX IX_EaStatementAudits_Statement ON dbo.EaStatementAudits (StatementId, Id DESC);
END;
GO

IF OBJECT_ID(N'dbo.EaEmployerSettings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EaEmployerSettings
    (
        Id                 BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EaEmployerSettings PRIMARY KEY,
        CompanyId          BIGINT        NOT NULL,
        EmployerTin        NVARCHAR(60)  NULL,
        EmployerENo        NVARCHAR(60)  NULL,
        OfficerName        NVARCHAR(200) NULL,
        OfficerDesignation NVARCHAR(200) NULL,
        LhdnBranch         NVARCHAR(100) NULL,
        UpdatedBy          NVARCHAR(200) NULL,
        UpdatedAt          DATETIME2     NULL
    );

    CREATE UNIQUE INDEX UX_EaEmployerSettings_Company ON dbo.EaEmployerSettings (CompanyId);
END;
GO

-- ---------------------------------------------------------------------
-- Navigation modules and default access
-- ---------------------------------------------------------------------
IF OBJECT_ID(N'dbo.modules', N'U') IS NOT NULL
BEGIN
    DECLARE @payroll bigint = COALESCE(
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'PAYROLL' AND deleted_at IS NULL),
        (SELECT TOP (1) id FROM dbo.modules WHERE module_code = 'DASHBOARD' AND deleted_at IS NULL));

    -- HR review and approval page: create/edit (correct boxes), approve (confirm and issue),
    -- export (PDF), sensitive (see and change identity numbers).
    IF @payroll IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'PAYROLL_EA_FORM')
        INSERT dbo.modules(module_code, module_name, parent_module_id, sort_order, is_active, created_at,
                           module_type, route_slug, supports_create, supports_edit, supports_delete,
                           supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope)
        SELECT 'PAYROLL_EA_FORM', N'EA Forms', @payroll,
               COALESCE((SELECT MAX(sort_order) FROM dbo.modules m WHERE m.parent_module_id = @payroll), 0) + 1,
               1, SYSDATETIMEOFFSET(), 'PAGE', 'payroll-ea-form', 0, 1, 0, 1, 1, 1, 1, 'COMPANY', 'COMPANY';

    -- Employee self-service page: modelled on My Payslip (same scope and default audience).
    IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'MY_EA_FORM')
       AND EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'MY_PAYSLIP')
        INSERT dbo.modules(module_code, module_name, parent_module_id, sort_order, is_active, created_at,
                           module_type, route_slug, supports_create, supports_edit, supports_delete,
                           supports_approve, supports_export, is_sensitive, is_system, workspace_scope, data_scope)
        SELECT 'MY_EA_FORM', N'My EA Form', parent_module_id,
               COALESCE((SELECT MAX(sort_order) FROM dbo.modules m WHERE m.parent_module_id = p.parent_module_id), 0) + 1,
               1, SYSDATETIMEOFFSET(), 'PAGE', 'my-ea-form', 0, 0, 0, 0, 1, 1, p.is_system, p.workspace_scope, p.data_scope
        FROM dbo.modules p WHERE p.module_code = 'MY_PAYSLIP';

    IF OBJECT_ID(N'dbo.role_module_permissions', N'U') IS NOT NULL
    BEGIN
        -- Same rights as Payroll Run for the HR review page (falls back to HR_MANAGER / SUPER_ADMIN below).
        INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                           can_delete, can_approve, can_export, can_view_sensitive)
        SELECT p.company_id, p.role_id, m.id, p.can_view, 0, p.can_edit, 0, 1, 1, 1
        FROM dbo.role_module_permissions p
        JOIN dbo.modules old ON old.id = p.module_id AND old.route_slug = 'payroll-run'
        JOIN dbo.modules m ON m.module_code = 'PAYROLL_EA_FORM'
        WHERE p.can_view = 1 AND p.can_edit = 1
          AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions x
                          WHERE x.role_id = p.role_id AND x.module_id = m.id
                            AND (x.company_id = p.company_id OR (x.company_id IS NULL AND p.company_id IS NULL)));

        DECLARE @scopes TABLE (company_id bigint NULL);
        INSERT @scopes VALUES (NULL);
        INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;
        INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                           can_delete, can_approve, can_export, can_view_sensitive)
        SELECT s.company_id, r.id, m.id, 1, 0, 1, 0, 1, 1, 1
        FROM @scopes s
        CROSS JOIN dbo.roles r
        JOIN dbo.modules m ON m.module_code = 'PAYROLL_EA_FORM'
        WHERE r.deleted_at IS NULL AND r.role_code IN ('HR_MANAGER', 'SUPER_ADMIN')
          AND NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions x
                          WHERE x.role_id = r.id AND x.module_id = m.id
                            AND (x.company_id = s.company_id OR (x.company_id IS NULL AND s.company_id IS NULL)));

        -- Everyone who can open My Payslip can open My EA Form.
        INSERT dbo.role_module_permissions(company_id, role_id, module_id, can_view, can_create, can_edit,
                                           can_delete, can_approve, can_export, can_view_sensitive)
        SELECT p.company_id, p.role_id, m.id, p.can_view, 0, 0, 0, 0, p.can_export, p.can_view_sensitive
        FROM dbo.role_module_permissions p
        JOIN dbo.modules old ON old.id = p.module_id AND old.module_code = 'MY_PAYSLIP'
        JOIN dbo.modules m ON m.module_code = 'MY_EA_FORM'
        WHERE NOT EXISTS (SELECT 1 FROM dbo.role_module_permissions x
                          WHERE x.role_id = p.role_id AND x.module_id = m.id
                            AND (x.company_id = p.company_id OR (x.company_id IS NULL AND p.company_id IS NULL)));
    END;
END;
GO
