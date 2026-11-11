SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 56600,'Unexpected database.',1;
IF ISNULL(TRY_CONVERT(int,SESSION_CONTEXT(N'ApproveCompensationReviews')),0)<>1 THROW 56601,'Explicit compensation migration approval required.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @lock int;
 EXEC @lock=sys.sp_getapplock @Resource=N'HRMS.CompensationReviews',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
 IF @lock<0 THROW 56602,'Migration is busy.',1;
 IF OBJECT_ID('dbo.compensation_reviews','U') IS NULL
 BEGIN
 CREATE TABLE dbo.compensation_reviews(
 Id bigint IDENTITY PRIMARY KEY,CompanyId bigint NOT NULL REFERENCES dbo.companies(id),EmployeeId bigint NOT NULL REFERENCES dbo.employees(id),
 AppraisalId bigint NULL REFERENCES dbo.appraisals(id),CertificateId bigint NULL REFERENCES dbo.course_certificates(id),AppraisalRevision int NULL,
 SalaryHistoryId bigint NOT NULL REFERENCES dbo.employee_salary_history(id),SalaryVersion nvarchar(24) NOT NULL,PreviousSalary decimal(18,2) NOT NULL,ProposedSalary decimal(18,2) NULL,BonusAmount decimal(18,2) NOT NULL,
 EffectiveDate date NOT NULL,PayPeriod nvarchar(7) NOT NULL,Reason nvarchar(1000) NOT NULL,Evidence nvarchar(max) NOT NULL,
 Status nvarchar(20) NOT NULL,ActiveEvidence bit NOT NULL,CreatedBy bigint NOT NULL REFERENCES dbo.users(id),ProposerEmployeeId bigint NOT NULL REFERENCES dbo.employees(id),ApprovedBy bigint NULL REFERENCES dbo.users(id),
 CreatedAt datetimeoffset NOT NULL,ApprovedAt datetimeoffset NULL,AppliedAt datetimeoffset NULL,DecisionReason nvarchar(1000) NULL,
 AppliedSalaryId bigint NULL REFERENCES dbo.employee_salary_history(id),AppliedBonusId bigint NULL REFERENCES dbo.EmployeeBonuses(Id),RowVersion rowversion NOT NULL,
 CONSTRAINT CK_compensation_status CHECK(Status IN('Draft','Submitted','Approved','Rejected','Applied','Cancelled')),
 CONSTRAINT CK_compensation_evidence CHECK(AppraisalId IS NOT NULL OR CertificateId IS NOT NULL),
 CONSTRAINT CK_compensation_amounts CHECK(PreviousSalary>0 AND (ProposedSalary IS NULL OR ProposedSalary>PreviousSalary) AND BonusAmount>=0 AND (ProposedSalary IS NOT NULL OR BonusAmount>0)),
 CONSTRAINT CK_compensation_approval CHECK(Status NOT IN('Approved','Applied') OR (ApprovedBy IS NOT NULL AND ApprovedBy<>CreatedBy AND ApprovedAt IS NOT NULL)),
 CONSTRAINT CK_compensation_applied CHECK(Status<>'Applied' OR AppliedAt IS NOT NULL));
 CREATE UNIQUE INDEX UX_compensation_appraisal ON dbo.compensation_reviews(CompanyId,EmployeeId,AppraisalId) WHERE ActiveEvidence=1 AND AppraisalId IS NOT NULL;
 CREATE UNIQUE INDEX UX_compensation_certificate ON dbo.compensation_reviews(CompanyId,EmployeeId,CertificateId) WHERE ActiveEvidence=1 AND CertificateId IS NOT NULL;
 END;
 DECLARE @parent bigint=(SELECT TOP(1) id FROM dbo.modules WHERE module_code='PAYROLL' AND module_type='GROUP' AND deleted_at IS NULL);
 IF @parent IS NULL THROW 56603,'Payroll parent module is missing.',1;
 IF EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='COMPENSATION_REVIEWS' AND (route_slug<>'compensation-reviews' OR workspace_scope<>'COMPANY')) THROW 56604,'Module code collision.',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='COMPENSATION_REVIEWS')
 INSERT dbo.modules(parent_module_id,module_code,module_name,module_type,route_slug,data_scope,workspace_scope,sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at)
 VALUES(@parent,'COMPENSATION_REVIEWS',N'Compensation Reviews','PAGE','compensation-reviews','COMPANY','COMPANY',85,1,1,1,1,1,0,1,0,SYSDATETIMEOFFSET());
 /* No automatic grants: company administrators explicitly assign compensation rights. */
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
