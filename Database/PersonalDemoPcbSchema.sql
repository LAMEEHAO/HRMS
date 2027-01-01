SET XACT_ABORT ON;
IF DB_NAME() <> 'HRMS' OR NOT EXISTS (SELECT 1 FROM dbo.companies WHERE company_code='PERSONAL_DEMO')
    THROW 51000, 'Expected the personal Docker database.', 1;

BEGIN TRANSACTION;

-- These table and index definitions match the SQL Server EF model.
IF OBJECT_ID(N'dbo.PcbTaxYears', N'U') IS NULL
    CREATE TABLE dbo.[PcbTaxYears] (
        [TaxYear] int NOT NULL,
        [IsVerified] bit NOT NULL,
        [VerifiedBy] nvarchar(200) NULL,
        [VerifiedAt] datetime2 NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(200) NULL,
        CONSTRAINT [PK_PcbTaxYears] PRIMARY KEY ([TaxYear])
    );

IF OBJECT_ID(N'dbo.PcbTaxReliefs', N'U') IS NULL
    CREATE TABLE dbo.[PcbTaxReliefs] (
        [Id] int NOT NULL IDENTITY,
        [TaxYear] int NOT NULL,
        [Code] nvarchar(40) NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [Kind] nvarchar(12) NOT NULL,
        [AnnualLimit] decimal(18,2) NOT NULL,
        [IsPerUnit] bit NOT NULL,
        [GroupCode] nvarchar(30) NULL,
        [GroupLimit] decimal(18,2) NULL,
        [ValidFromYear] int NULL,
        [ValidToYear] int NULL,
        [SortOrder] int NOT NULL,
        [IsActive] bit NOT NULL,
        [Notes] nvarchar(300) NULL,
        CONSTRAINT [PK_PcbTaxReliefs] PRIMARY KEY ([Id])
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.PcbTaxReliefs') AND name=N'IX_PcbTaxReliefs_TaxYear_Code')
    CREATE UNIQUE INDEX [IX_PcbTaxReliefs_TaxYear_Code] ON dbo.[PcbTaxReliefs] ([TaxYear], [Code]);

IF OBJECT_ID(N'dbo.PcbTaxBrackets', N'U') IS NULL
    CREATE TABLE dbo.[PcbTaxBrackets] (
        [Id] int NOT NULL IDENTITY,
        [PayrollSetupId] int NOT NULL,
        [TaxYear] int NOT NULL,
        [BracketOrder] int NOT NULL,
        [LowerLimit] decimal(18,2) NOT NULL,
        [UpperLimit] decimal(18,2) NOT NULL,
        [TaxRate] decimal(18,6) NOT NULL,
        [BaseTaxCategory1And3] decimal(18,2) NOT NULL,
        [BaseTaxCategory2] decimal(18,2) NOT NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_PcbTaxBrackets] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_PcbTaxBrackets_PayrollSetup_PayrollSetupId] FOREIGN KEY ([PayrollSetupId]) REFERENCES [PayrollSetup] ([Id]) ON DELETE CASCADE
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.PcbTaxBrackets') AND name=N'IX_PcbTaxBrackets_PayrollSetupId')
    CREATE INDEX [IX_PcbTaxBrackets_PayrollSetupId] ON dbo.[PcbTaxBrackets] ([PayrollSetupId]);

IF OBJECT_ID(N'dbo.EmployeePcbProfiles', N'U') IS NULL
    CREATE TABLE dbo.[EmployeePcbProfiles] (
        [Id] bigint NOT NULL IDENTITY,
        [EmployeeId] bigint NOT NULL,
        [TaxYear] int NOT NULL,
        [ResidencyStatus] nvarchar(15) NOT NULL,
        [TaxCategory] int NOT NULL,
        [ChildrenStandard] int NOT NULL,
        [ChildrenHigherEducation] int NOT NULL,
        [DisabledChildren] int NOT NULL,
        [DisabledChildrenHigherEducation] int NOT NULL,
        [IsDisabledIndividual] bit NOT NULL,
        [IsSpouseDisabled] bit NOT NULL,
        [BroughtForwardGross] decimal(18,2) NOT NULL,
        [BroughtForwardEpf] decimal(18,2) NOT NULL,
        [BroughtForwardMtd] decimal(18,2) NOT NULL,
        [BroughtForwardZakat] decimal(18,2) NOT NULL,
        [BroughtForwardReliefs] decimal(18,2) NOT NULL,
        [Tp1ReceivedOn] date NULL,
        [Tp3ReceivedOn] date NULL,
        [Remarks] nvarchar(500) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(200) NULL,
        [UpdatedAt] datetime2 NULL,
        [UpdatedBy] nvarchar(200) NULL,
        CONSTRAINT [PK_EmployeePcbProfiles] PRIMARY KEY ([Id])
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.EmployeePcbProfiles') AND name=N'IX_EmployeePcbProfiles_EmployeeId_TaxYear')
    CREATE UNIQUE INDEX [IX_EmployeePcbProfiles_EmployeeId_TaxYear] ON dbo.[EmployeePcbProfiles] ([EmployeeId], [TaxYear]);

IF OBJECT_ID(N'dbo.EmployeePcbReliefClaims', N'U') IS NULL
    CREATE TABLE dbo.[EmployeePcbReliefClaims] (
        [Id] bigint NOT NULL IDENTITY,
        [EmployeeId] bigint NOT NULL,
        [TaxYear] int NOT NULL,
        [TaxMonth] int NOT NULL,
        [ClaimType] nvarchar(10) NOT NULL,
        [ReliefId] int NULL,
        [Amount] decimal(18,2) NOT NULL,
        [Description] nvarchar(300) NULL,
        [DocumentReference] nvarchar(100) NULL,
        [DeductedFromPayslip] bit NOT NULL,
        [Status] nvarchar(10) NOT NULL,
        [SubmittedAt] datetime2 NOT NULL,
        [ApprovedBy] nvarchar(200) NULL,
        [ApprovedAt] datetime2 NULL,
        [RejectionReason] nvarchar(300) NULL,
        CONSTRAINT [PK_EmployeePcbReliefClaims] PRIMARY KEY ([Id])
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.EmployeePcbReliefClaims') AND name=N'IX_EmployeePcbReliefClaims_EmployeeId_TaxYear_TaxMonth')
    CREATE INDEX [IX_EmployeePcbReliefClaims_EmployeeId_TaxYear_TaxMonth] ON dbo.[EmployeePcbReliefClaims] ([EmployeeId], [TaxYear], [TaxMonth]);

IF OBJECT_ID(N'dbo.EmployeePcbHistory', N'U') IS NULL
    CREATE TABLE dbo.[EmployeePcbHistory] (
        [Id] bigint NOT NULL IDENTITY,
        [EmployeeId] bigint NOT NULL,
        [TaxYear] int NOT NULL,
        [TaxMonth] int NOT NULL,
        [PayrollRunId] int NULL,
        [ResidencyStatus] nvarchar(15) NOT NULL,
        [TaxCategory] int NOT NULL,
        [UsedDefaultProfile] bit NOT NULL,
        [GrossNormal] decimal(18,2) NOT NULL,
        [EpfNormal] decimal(18,2) NOT NULL,
        [GrossAdditional] decimal(18,2) NOT NULL,
        [EpfAdditional] decimal(18,2) NOT NULL,
        [ReliefsCurrentMonth] decimal(18,2) NOT NULL,
        [ZakatCurrentMonth] decimal(18,2) NOT NULL,
        [AccGross] decimal(18,2) NOT NULL,
        [AccEpf] decimal(18,2) NOT NULL,
        [AccReliefs] decimal(18,2) NOT NULL,
        [AccMtd] decimal(18,2) NOT NULL,
        [AccZakat] decimal(18,2) NOT NULL,
        [RemainingMonths] int NOT NULL,
        [CompulsoryReliefs] decimal(18,2) NOT NULL,
        [ChargeableIncome] decimal(18,2) NOT NULL,
        [BandLower] decimal(18,2) NOT NULL,
        [Rate] decimal(9,4) NOT NULL,
        [BaseTax] decimal(18,2) NOT NULL,
        [AnnualTax] decimal(18,2) NOT NULL,
        [NormalMtd] decimal(18,2) NOT NULL,
        [NetNormalMtd] decimal(18,2) NOT NULL,
        [AdditionalMtd] decimal(18,2) NOT NULL,
        [MtdPaid] decimal(18,2) NOT NULL,
        [SpecVersion] nvarchar(20) NOT NULL,
        [Notes] nvarchar(300) NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_EmployeePcbHistory] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_EmployeePcbHistory_PayrollRuns_PayrollRunId] FOREIGN KEY ([PayrollRunId]) REFERENCES [PayrollRuns] ([PayrollRunID]) ON DELETE CASCADE
    );

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.EmployeePcbHistory') AND name=N'IX_EmployeePcbHistory_EmployeeId_TaxYear_TaxMonth')
    CREATE UNIQUE INDEX [IX_EmployeePcbHistory_EmployeeId_TaxYear_TaxMonth] ON dbo.[EmployeePcbHistory] ([EmployeeId], [TaxYear], [TaxMonth]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.EmployeePcbHistory') AND name=N'IX_EmployeePcbHistory_PayrollRunId')
    CREATE INDEX [IX_EmployeePcbHistory_PayrollRunId] ON dbo.[EmployeePcbHistory] ([PayrollRunId]);

IF COL_LENGTH(N'dbo.EmployeeEpfSettings', N'Age60Above') IS NULL
BEGIN
    ALTER TABLE dbo.EmployeeEpfSettings ADD Age60Above bit NOT NULL DEFAULT 0;
    IF COL_LENGTH(N'dbo.EmployeeEpfSettings', N'AgeUnder60') IS NOT NULL
        EXEC sys.sp_executesql N'UPDATE dbo.EmployeeEpfSettings SET Age60Above=1-AgeUnder60;';
END;

COMMIT;
