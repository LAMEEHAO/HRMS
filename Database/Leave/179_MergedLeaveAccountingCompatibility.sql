/* Additive compatibility setup. Run before 03_LeaveBalanceProcedures.sql and AccountingV2.sql.
   Never regenerates balances, rewrites salaries, or grants permissions. */
SET XACT_ABORT ON;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
 THROW 56980, 'Use HRMS or an isolated HRMS_Tests database.', 1;
IF COALESCE(TRY_CONVERT(int,SESSION_CONTEXT(N'ApproveMergedBranchSetup')),0)<>1
 THROW 56981, 'Explicit merged-branch setup approval is required.', 1;
BEGIN TRANSACTION;
IF COL_LENGTH('dbo.LeaveTypes','ProRateFirstYear') IS NULL
 ALTER TABLE dbo.LeaveTypes ADD ProRateFirstYear bit NOT NULL CONSTRAINT DF_LeaveTypes_ProRateFirstYear DEFAULT(0);
IF COL_LENGTH('dbo.LeaveTypes','ProRateRounding') IS NULL
 ALTER TABLE dbo.LeaveTypes ADD ProRateRounding nvarchar(20) NOT NULL CONSTRAINT DF_LeaveTypes_ProRateRounding DEFAULT(N'NearestHalf');
IF COL_LENGTH('dbo.LeaveTypes','RequiresAttachment') IS NULL
 ALTER TABLE dbo.LeaveTypes ADD RequiresAttachment bit NOT NULL CONSTRAINT DF_LeaveTypes_RequiresAttachment DEFAULT(0);
IF COL_LENGTH('dbo.LeaveTypes','MinNoticeDays') IS NULL
 ALTER TABLE dbo.LeaveTypes ADD MinNoticeDays int NOT NULL CONSTRAINT DF_LeaveTypes_MinNoticeDays DEFAULT(0);
IF OBJECT_ID('dbo.LeaveEntitlementRules','U') IS NULL
 CREATE TABLE dbo.LeaveEntitlementRules(
 Id int IDENTITY PRIMARY KEY, LeaveTypeID int NOT NULL REFERENCES dbo.LeaveTypes(LeaveTypeID),
 MinYearsService decimal(9,2) NOT NULL, MaxYearsService decimal(9,2) NULL,
 Grade nvarchar(50) NULL, EmploymentType nvarchar(50) NULL,
 Days decimal(18,2) NOT NULL, Notes nvarchar(200) NULL, IsActive bit NOT NULL DEFAULT(1));
/* Normalize the editor's code/name fields for calculation, retaining the original tier
   fallback. Unknown specific codes are excluded, never widened into an 'all staff' rule. */
DECLARE @rulesSql nvarchar(max) = N'CREATE OR ALTER VIEW dbo.LeaveEntitlementCalculationRules AS
 SELECT r.Id,r.LeaveTypeID,r.MinYearsService AS MinYearsOfService,
 r.MaxYearsService AS MaxYearsOfService,r.Days AS EntitlementDays,r.IsActive,
 g.id AS JobGradeId,e.id AS EmploymentTypeId,1 AS RulePriority
 FROM dbo.LeaveEntitlementRules r JOIN dbo.LeaveTypes lt ON lt.LeaveTypeID=r.LeaveTypeID
 LEFT JOIN dbo.job_grades g ON (g.grade_code=r.Grade OR g.grade_name=r.Grade) AND g.deleted_at IS NULL
 LEFT JOIN dbo.reference_values e ON (e.value_code=r.EmploymentType OR e.value_name=r.EmploymentType)
 AND e.deleted_at IS NULL AND (e.company_id IS NULL OR e.company_id=lt.CompanyId)
 AND EXISTS(SELECT 1 FROM dbo.reference_types t WHERE t.id=e.reference_type_id AND t.type_code=''EMPLOYMENT_TYPE'')
 WHERE (NULLIF(LTRIM(RTRIM(r.Grade)),'''') IS NULL OR g.id IS NOT NULL)
 AND (NULLIF(LTRIM(RTRIM(r.EmploymentType)),'''') IS NULL OR e.id IS NOT NULL)';
IF OBJECT_ID(N'dbo.LeaveEntitlementTiers', N'U') IS NOT NULL
 SET @rulesSql += N'
 UNION ALL
 SELECT -t.Id,t.LeaveTypeID,t.MinYearsOfService,NULL,t.Days,CAST(1 AS bit),
 CAST(NULL AS bigint),CAST(NULL AS bigint),0 FROM dbo.LeaveEntitlementTiers t';
EXEC sys.sp_executesql @rulesSql;
COMMIT;
