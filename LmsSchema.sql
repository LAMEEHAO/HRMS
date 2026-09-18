/* HQHRMS LMS schema extension. Run once against the existing HRMS database. */
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH('dbo.Courses', 'ThumbnailUrl') IS NULL
    ALTER TABLE dbo.Courses ADD ThumbnailUrl nvarchar(500) NULL;
IF COL_LENGTH('dbo.Courses', 'CertificateValidityMonths') IS NULL
    ALTER TABLE dbo.Courses ADD CertificateValidityMonths int NULL;
IF COL_LENGTH('dbo.CourseEnrollments', 'EmployeeID') IS NULL
    ALTER TABLE dbo.CourseEnrollments ADD EmployeeID int NULL;
IF COL_LENGTH('dbo.CourseEnrollments', 'UserId') IS NULL
    ALTER TABLE dbo.CourseEnrollments ADD UserId nvarchar(450) NULL;
IF COL_LENGTH('dbo.CourseEnrollments', 'CompletedItemsCsv') IS NULL
    ALTER TABLE dbo.CourseEnrollments ADD CompletedItemsCsv nvarchar(2000) NOT NULL CONSTRAINT DF_CourseEnrollments_CompletedItemsCsv DEFAULT ('');
IF COL_LENGTH('dbo.CourseEnrollments', 'EnrolledAt') IS NULL
    ALTER TABLE dbo.CourseEnrollments ADD EnrolledAt datetime2 NOT NULL CONSTRAINT DF_CourseEnrollments_EnrolledAt DEFAULT (SYSUTCDATETIME());

IF OBJECT_ID('dbo.CourseModules', 'U') IS NULL
    CREATE TABLE dbo.CourseModules (
        ModuleID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CourseModules PRIMARY KEY,
        CourseID int NOT NULL, Title nvarchar(200) NOT NULL, DurationMinutes int NOT NULL, SortOrder int NOT NULL,
        CONSTRAINT FK_CourseModules_Courses FOREIGN KEY (CourseID) REFERENCES dbo.Courses(CourseID) ON DELETE CASCADE);
IF OBJECT_ID('dbo.CourseContentBlocks', 'U') IS NULL
    CREATE TABLE dbo.CourseContentBlocks (
        BlockID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CourseContentBlocks PRIMARY KEY,
        ModuleID int NOT NULL, Type nvarchar(20) NOT NULL, Content nvarchar(max) NOT NULL, SortOrder int NOT NULL,
        CONSTRAINT FK_CourseContentBlocks_CourseModules FOREIGN KEY (ModuleID) REFERENCES dbo.CourseModules(ModuleID) ON DELETE CASCADE);
IF OBJECT_ID('dbo.CourseQuizzes', 'U') IS NULL
    CREATE TABLE dbo.CourseQuizzes (
        QuizID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CourseQuizzes PRIMARY KEY,
        CourseID int NOT NULL, Title nvarchar(200) NOT NULL, PassingScore int NOT NULL, DurationMinutes int NOT NULL,
        CONSTRAINT UQ_CourseQuizzes_CourseID UNIQUE (CourseID),
        CONSTRAINT FK_CourseQuizzes_Courses FOREIGN KEY (CourseID) REFERENCES dbo.Courses(CourseID) ON DELETE CASCADE);
IF OBJECT_ID('dbo.QuizQuestions', 'U') IS NULL
    CREATE TABLE dbo.QuizQuestions (
        QuestionID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuizQuestions PRIMARY KEY,
        QuizID int NOT NULL, Text nvarchar(max) NOT NULL, SortOrder int NOT NULL,
        CONSTRAINT FK_QuizQuestions_CourseQuizzes FOREIGN KEY (QuizID) REFERENCES dbo.CourseQuizzes(QuizID) ON DELETE CASCADE);
IF OBJECT_ID('dbo.QuizOptions', 'U') IS NULL
    CREATE TABLE dbo.QuizOptions (
        OptionID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuizOptions PRIMARY KEY,
        QuestionID int NOT NULL, Text nvarchar(max) NOT NULL, SortOrder int NOT NULL, IsCorrect bit NOT NULL,
        CONSTRAINT FK_QuizOptions_QuizQuestions FOREIGN KEY (QuestionID) REFERENCES dbo.QuizQuestions(QuestionID) ON DELETE CASCADE);
IF OBJECT_ID('dbo.Certificates', 'U') IS NULL
    CREATE TABLE dbo.Certificates (
        CertificateID int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Certificates PRIMARY KEY,
        EnrollmentID int NOT NULL, CertificateCode nvarchar(50) NOT NULL, IssueDate datetime2 NOT NULL, ExpiryDate datetime2 NULL,
        CONSTRAINT UQ_Certificates_CertificateCode UNIQUE (CertificateCode),
        CONSTRAINT UQ_Certificates_EnrollmentID UNIQUE (EnrollmentID),
        CONSTRAINT FK_Certificates_CourseEnrollments FOREIGN KEY (EnrollmentID) REFERENCES dbo.CourseEnrollments(EnrollmentID) ON DELETE CASCADE);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CourseEnrollments_CourseID_UserId' AND object_id = OBJECT_ID('dbo.CourseEnrollments'))
    CREATE INDEX IX_CourseEnrollments_CourseID_UserId ON dbo.CourseEnrollments (CourseID, UserId);

COMMIT TRANSACTION;
