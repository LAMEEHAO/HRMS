/* Skip this script if you add the entities through an EF migration instead. */

CREATE TABLE dbo.ContributionSchedules (
    Id            INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ContributionSchedules PRIMARY KEY,
    Scheme        NVARCHAR(10)  NOT NULL,
    EffectiveFrom DATE          NOT NULL,
    Status        NVARCHAR(20)  NOT NULL CONSTRAINT DF_ContributionSchedules_Status DEFAULT 'Draft',
    IsVerified    BIT           NOT NULL CONSTRAINT DF_ContributionSchedules_IsVerified DEFAULT 0,
    UploadedBy    NVARCHAR(256) NULL,
    UploadedAt    DATETIME2     NOT NULL,
    VerifiedBy    NVARCHAR(256) NULL,
    VerifiedAt    DATETIME2     NULL,
    CONSTRAINT CK_ContributionSchedules_Scheme CHECK (Scheme IN ('SOCSO', 'EIS'))
);

CREATE INDEX IX_ContributionSchedules_Lookup
    ON dbo.ContributionSchedules (Scheme, IsVerified, EffectiveFrom);

CREATE TABLE dbo.ContributionScheduleBands (
    Id                   INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ContributionScheduleBands PRIMARY KEY,
    ScheduleId           INT           NOT NULL,
    LowerWage            DECIMAL(18,2) NOT NULL,
    UpperWage            DECIMAL(18,2) NOT NULL,
    EmployerAmount       DECIMAL(18,2) NOT NULL,
    EmployeeAmount       DECIMAL(18,2) NOT NULL,
    TotalAmount          DECIMAL(18,2) NOT NULL,
    SecondEmployerAmount DECIMAL(18,2) NOT NULL CONSTRAINT DF_CSB_SecondEr  DEFAULT 0,
    SecondEmployeeAmount DECIMAL(18,2) NOT NULL CONSTRAINT DF_CSB_SecondEe  DEFAULT 0,
    SecondTotalAmount    DECIMAL(18,2) NOT NULL CONSTRAINT DF_CSB_SecondTot DEFAULT 0,
    CONSTRAINT FK_ContributionScheduleBands_Schedule
        FOREIGN KEY (ScheduleId) REFERENCES dbo.ContributionSchedules (Id) ON DELETE CASCADE
);

CREATE INDEX IX_ContributionScheduleBands_Schedule
    ON dbo.ContributionScheduleBands (ScheduleId, UpperWage);

CREATE TABLE dbo.ContributionScheduleFiles (
    Id             INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ContributionScheduleFiles PRIMARY KEY,
    ScheduleId     INT           NOT NULL,
    FileName       NVARCHAR(260) NOT NULL,
    StoredFileName NVARCHAR(100) NOT NULL,
    ContentType    NVARCHAR(100) NULL,
    Sha256         NVARCHAR(64)  NULL,
    UploadedBy     NVARCHAR(256) NULL,
    UploadedAt     DATETIME2     NOT NULL,
    CONSTRAINT FK_ContributionScheduleFiles_Schedule
        FOREIGN KEY (ScheduleId) REFERENCES dbo.ContributionSchedules (Id) ON DELETE CASCADE
);

CREATE INDEX IX_ContributionScheduleFiles_Schedule
    ON dbo.ContributionScheduleFiles (ScheduleId);