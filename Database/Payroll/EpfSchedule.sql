/* =====================================================================
   EPF schedules: new tables + PayrollSetup.EpfCalculationMode
   Target: SQL Server. Safe to run more than once: it creates what is
   missing and adds any missing columns or indexes to what already exists.
   Table names follow the EF mapping in EpfScheduleEntities.cs and the
   PayrollSetup DbSet. If your PayrollSetup table has another name,
   change it in section 1 only.
   ===================================================================== */

/* ---------------------------------------------------------------------
   1. PayrollSetup.EpfCalculationMode  ("Formula" | "Schedule")
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.PayrollSetup', N'U') IS NULL
    THROW 50000, N'Table dbo.PayrollSetup was not found. Edit the table name in section 1 of this script.', 1;
GO

IF COL_LENGTH(N'dbo.PayrollSetup', N'EpfCalculationMode') IS NULL
    ALTER TABLE dbo.PayrollSetup
        ADD EpfCalculationMode nvarchar(20) NOT NULL
            CONSTRAINT DF_PayrollSetup_EpfCalculationMode DEFAULT N'Formula';
GO

/* ---------------------------------------------------------------------
   2. dbo.EpfSchedules
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.EpfSchedules', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EpfSchedules
    (
        Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EpfSchedules PRIMARY KEY,
        PartCode      nvarchar(10)  NOT NULL,
        EffectiveFrom datetime2(7)  NOT NULL,
        Status        nvarchar(20)  NOT NULL CONSTRAINT DF_EpfSchedules_Status DEFAULT N'Draft',
        IsVerified    bit           NOT NULL CONSTRAINT DF_EpfSchedules_IsVerified DEFAULT 0,
        UploadedBy    nvarchar(256) NULL,
        UploadedAt    datetime2(7)  NOT NULL CONSTRAINT DF_EpfSchedules_UploadedAt DEFAULT SYSUTCDATETIME(),
        VerifiedBy    nvarchar(256) NULL,
        VerifiedAt    datetime2(7)  NULL
    );
END
GO

-- Columns that may be missing if the table was created earlier by hand
IF COL_LENGTH(N'dbo.EpfSchedules', N'PartCode') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD PartCode nvarchar(10) NOT NULL CONSTRAINT DF_EpfSchedules_PartCode DEFAULT N'A';
IF COL_LENGTH(N'dbo.EpfSchedules', N'EffectiveFrom') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD EffectiveFrom datetime2(7) NOT NULL CONSTRAINT DF_EpfSchedules_EffectiveFrom DEFAULT SYSUTCDATETIME();
IF COL_LENGTH(N'dbo.EpfSchedules', N'Status') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD Status nvarchar(20) NOT NULL CONSTRAINT DF_EpfSchedules_Status DEFAULT N'Draft';
IF COL_LENGTH(N'dbo.EpfSchedules', N'IsVerified') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD IsVerified bit NOT NULL CONSTRAINT DF_EpfSchedules_IsVerified DEFAULT 0;
IF COL_LENGTH(N'dbo.EpfSchedules', N'UploadedBy') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD UploadedBy nvarchar(256) NULL;
IF COL_LENGTH(N'dbo.EpfSchedules', N'UploadedAt') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD UploadedAt datetime2(7) NOT NULL CONSTRAINT DF_EpfSchedules_UploadedAt DEFAULT SYSUTCDATETIME();
IF COL_LENGTH(N'dbo.EpfSchedules', N'VerifiedBy') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD VerifiedBy nvarchar(256) NULL;
IF COL_LENGTH(N'dbo.EpfSchedules', N'VerifiedAt') IS NULL
    ALTER TABLE dbo.EpfSchedules ADD VerifiedAt datetime2(7) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EpfSchedules_PartCode_EffectiveFrom' AND object_id = OBJECT_ID(N'dbo.EpfSchedules'))
    CREATE INDEX IX_EpfSchedules_PartCode_EffectiveFrom ON dbo.EpfSchedules (PartCode, EffectiveFrom);
GO

/* ---------------------------------------------------------------------
   3. dbo.EpfScheduleBands
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.EpfScheduleBands', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EpfScheduleBands
    (
        Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EpfScheduleBands PRIMARY KEY,
        ScheduleId     int           NOT NULL,
        LowerWage      decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_LowerWage DEFAULT 0,
        UpperWage      decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_UpperWage DEFAULT 0,
        EmployerAmount decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_EmployerAmount DEFAULT 0,
        EmployeeAmount decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_EmployeeAmount DEFAULT 0,
        TotalAmount    decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_TotalAmount DEFAULT 0
    );
END
GO

IF COL_LENGTH(N'dbo.EpfScheduleBands', N'LowerWage') IS NULL
    ALTER TABLE dbo.EpfScheduleBands ADD LowerWage decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_LowerWage DEFAULT 0;
IF COL_LENGTH(N'dbo.EpfScheduleBands', N'UpperWage') IS NULL
    ALTER TABLE dbo.EpfScheduleBands ADD UpperWage decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_UpperWage DEFAULT 0;
IF COL_LENGTH(N'dbo.EpfScheduleBands', N'EmployerAmount') IS NULL
    ALTER TABLE dbo.EpfScheduleBands ADD EmployerAmount decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_EmployerAmount DEFAULT 0;
IF COL_LENGTH(N'dbo.EpfScheduleBands', N'EmployeeAmount') IS NULL
    ALTER TABLE dbo.EpfScheduleBands ADD EmployeeAmount decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_EmployeeAmount DEFAULT 0;
IF COL_LENGTH(N'dbo.EpfScheduleBands', N'TotalAmount') IS NULL
    ALTER TABLE dbo.EpfScheduleBands ADD TotalAmount decimal(18,2) NOT NULL CONSTRAINT DF_EpfScheduleBands_TotalAmount DEFAULT 0;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_EpfScheduleBands_EpfSchedules_ScheduleId')
    ALTER TABLE dbo.EpfScheduleBands
        ADD CONSTRAINT FK_EpfScheduleBands_EpfSchedules_ScheduleId
        FOREIGN KEY (ScheduleId) REFERENCES dbo.EpfSchedules (Id) ON DELETE CASCADE;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EpfScheduleBands_ScheduleId_LowerWage' AND object_id = OBJECT_ID(N'dbo.EpfScheduleBands'))
    CREATE INDEX IX_EpfScheduleBands_ScheduleId_LowerWage ON dbo.EpfScheduleBands (ScheduleId, LowerWage);
GO

/* ---------------------------------------------------------------------
   4. dbo.EpfScheduleFiles  (source PDFs; the files themselves live on disk
      under App_Data/epf-schedules, this table only records them)
   --------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.EpfScheduleFiles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EpfScheduleFiles
    (
        Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_EpfScheduleFiles PRIMARY KEY,
        ScheduleId     int           NOT NULL,
        FileName       nvarchar(260) NOT NULL CONSTRAINT DF_EpfScheduleFiles_FileName DEFAULT N'',
        StoredFileName nvarchar(100) NOT NULL CONSTRAINT DF_EpfScheduleFiles_StoredFileName DEFAULT N'',
        ContentType    nvarchar(100) NOT NULL CONSTRAINT DF_EpfScheduleFiles_ContentType DEFAULT N'',
        Sha256         nvarchar(64)  NOT NULL CONSTRAINT DF_EpfScheduleFiles_Sha256 DEFAULT N'',
        UploadedBy     nvarchar(256) NULL,
        UploadedAt     datetime2(7)  NOT NULL CONSTRAINT DF_EpfScheduleFiles_UploadedAt DEFAULT SYSUTCDATETIME()
    );
END
GO

IF COL_LENGTH(N'dbo.EpfScheduleFiles', N'FileName') IS NULL
    ALTER TABLE dbo.EpfScheduleFiles ADD FileName nvarchar(260) NOT NULL CONSTRAINT DF_EpfScheduleFiles_FileName DEFAULT N'';
IF COL_LENGTH(N'dbo.EpfScheduleFiles', N'StoredFileName') IS NULL
    ALTER TABLE dbo.EpfScheduleFiles ADD StoredFileName nvarchar(100) NOT NULL CONSTRAINT DF_EpfScheduleFiles_StoredFileName DEFAULT N'';
IF COL_LENGTH(N'dbo.EpfScheduleFiles', N'ContentType') IS NULL
    ALTER TABLE dbo.EpfScheduleFiles ADD ContentType nvarchar(100) NOT NULL CONSTRAINT DF_EpfScheduleFiles_ContentType DEFAULT N'';
IF COL_LENGTH(N'dbo.EpfScheduleFiles', N'Sha256') IS NULL
    ALTER TABLE dbo.EpfScheduleFiles ADD Sha256 nvarchar(64) NOT NULL CONSTRAINT DF_EpfScheduleFiles_Sha256 DEFAULT N'';
IF COL_LENGTH(N'dbo.EpfScheduleFiles', N'UploadedBy') IS NULL
    ALTER TABLE dbo.EpfScheduleFiles ADD UploadedBy nvarchar(256) NULL;
IF COL_LENGTH(N'dbo.EpfScheduleFiles', N'UploadedAt') IS NULL
    ALTER TABLE dbo.EpfScheduleFiles ADD UploadedAt datetime2(7) NOT NULL CONSTRAINT DF_EpfScheduleFiles_UploadedAt DEFAULT SYSUTCDATETIME();
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_EpfScheduleFiles_EpfSchedules_ScheduleId')
    ALTER TABLE dbo.EpfScheduleFiles
        ADD CONSTRAINT FK_EpfScheduleFiles_EpfSchedules_ScheduleId
        FOREIGN KEY (ScheduleId) REFERENCES dbo.EpfSchedules (Id) ON DELETE CASCADE;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EpfScheduleFiles_ScheduleId' AND object_id = OBJECT_ID(N'dbo.EpfScheduleFiles'))
    CREATE INDEX IX_EpfScheduleFiles_ScheduleId ON dbo.EpfScheduleFiles (ScheduleId);
GO