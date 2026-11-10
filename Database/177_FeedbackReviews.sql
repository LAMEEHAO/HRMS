/* Additive peer/360 feedback. No score, salary, account or legacy grant changes.
   Run on a rehearsal database first, then approve the live deployment explicitly. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'ApproveFeedbackReviews')),0) <> 1
    THROW 56960,'Explicit feedback migration approval is required.',1;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 56961,'Unexpected database.',1;
BEGIN TRY
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'HRMS.FeedbackReviews',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 56962,'Feedback migration is busy.',1;
IF OBJECT_ID(N'dbo.feedback_rounds',N'U') IS NULL
CREATE TABLE dbo.feedback_rounds (
 id bigint IDENTITY PRIMARY KEY,
 company_id bigint NOT NULL REFERENCES dbo.companies(id),
 cycle_id bigint NOT NULL REFERENCES dbo.appraisal_cycles(id),
 name nvarchar(200) NOT NULL,
 kind nvarchar(10) NOT NULL CHECK(kind IN('PEER','360')),
 state nvarchar(20) NOT NULL CHECK(state IN('DRAFT','OPEN','RELEASED','CANCELLED')),
 due_date date NOT NULL,
 questions_json nvarchar(max) NOT NULL CHECK(ISJSON(questions_json)=1),
 created_by bigint NOT NULL REFERENCES dbo.users(id),
 created_at datetimeoffset(7) NOT NULL,
 row_version rowversion NOT NULL
);
IF OBJECT_ID(N'dbo.feedback_assignments',N'U') IS NULL
CREATE TABLE dbo.feedback_assignments (
 id bigint IDENTITY PRIMARY KEY,
 round_id bigint NOT NULL REFERENCES dbo.feedback_rounds(id),
 employee_id bigint NOT NULL REFERENCES dbo.employees(id),
 reviewer_id bigint NOT NULL REFERENCES dbo.employees(id),
 perspective nvarchar(20) NOT NULL CHECK(perspective IN('PEER','MANAGER','DIRECT_REPORT','COLLABORATOR')),
 answers_json nvarchar(max) NOT NULL CHECK(ISJSON(answers_json)=1),
 saved_at datetimeoffset(7) NULL,
 submitted_at datetimeoffset(7) NULL,
 submitted_by bigint NULL REFERENCES dbo.users(id),
 row_version rowversion NOT NULL,
 CONSTRAINT UQ_feedback_assignment UNIQUE(round_id,employee_id,reviewer_id),
 CONSTRAINT CK_feedback_not_self CHECK(employee_id<>reviewer_id),
 CONSTRAINT CK_feedback_submitted CHECK((submitted_at IS NULL AND submitted_by IS NULL) OR (submitted_at IS NOT NULL AND submitted_by IS NOT NULL))
);
IF OBJECT_ID(N'dbo.feedback_summaries',N'U') IS NULL
CREATE TABLE dbo.feedback_summaries (
 id bigint IDENTITY PRIMARY KEY,
 round_id bigint NOT NULL REFERENCES dbo.feedback_rounds(id),
 employee_id bigint NOT NULL REFERENCES dbo.employees(id),
 ratings_json nvarchar(max) NOT NULL CHECK(ISJSON(ratings_json)=1),
 strengths nvarchar(4000) NOT NULL,
 development nvarchar(4000) NOT NULL,
 released_at datetimeoffset(7) NOT NULL,
 released_by bigint NOT NULL REFERENCES dbo.users(id),
 row_version rowversion NOT NULL,
 CONSTRAINT UQ_feedback_summary UNIQUE(round_id,employee_id)
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.feedback_rounds') AND name='IX_feedback_company')
 CREATE INDEX IX_feedback_company ON dbo.feedback_rounds(company_id,created_at DESC);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.feedback_assignments') AND name='IX_feedback_inbox')
 CREATE INDEX IX_feedback_inbox ON dbo.feedback_assignments(reviewer_id,round_id) INCLUDE(submitted_at);
EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_feedback_round_guard ON dbo.feedback_rounds AFTER INSERT,UPDATE,DELETE AS
BEGIN
 SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.id=d.id WHERE i.id IS NULL)
  THROW 56963,''Feedback rounds must be retained.'',1;
 IF EXISTS(SELECT 1 FROM inserted i JOIN dbo.appraisal_cycles c ON c.id=i.cycle_id WHERE c.company_id<>i.company_id)
  THROW 56964,''Feedback cycle must belong to the same company.'',1;
 IF EXISTS(SELECT 1 FROM deleted d JOIN inserted i ON i.id=d.id WHERE
  i.company_id<>d.company_id OR i.cycle_id<>d.cycle_id OR i.kind<>d.kind OR i.created_by<>d.created_by OR
  (d.state<>''DRAFT'' AND (i.questions_json<>d.questions_json OR i.name<>d.name)) OR
  (d.state IN(''RELEASED'',''CANCELLED'')) OR
  (d.state=''OPEN'' AND i.state=''DRAFT''))
  THROW 56965,''Opened feedback definitions and terminal rounds are locked.'',1;
END');
EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_feedback_assignment_guard ON dbo.feedback_assignments AFTER INSERT,UPDATE,DELETE AS
BEGIN
 SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM deleted d JOIN dbo.feedback_rounds r ON r.id=d.round_id WHERE d.submitted_at IS NOT NULL OR r.state IN(''RELEASED'',''CANCELLED''))
  THROW 56966,''Submitted feedback is immutable.'',1;
 IF EXISTS(SELECT 1 FROM deleted d LEFT JOIN inserted i ON i.id=d.id JOIN dbo.feedback_rounds r ON r.id=d.round_id
  WHERE r.state<>''DRAFT'' AND (i.id IS NULL OR i.round_id<>d.round_id OR i.employee_id<>d.employee_id OR i.reviewer_id<>d.reviewer_id OR i.perspective<>d.perspective))
  THROW 56967,''Reviewer assignments lock on opening.'',1;
 IF EXISTS(SELECT 1 FROM inserted i LEFT JOIN deleted d ON d.id=i.id JOIN dbo.feedback_rounds r ON r.id=i.round_id
  JOIN dbo.employees e ON e.id=i.employee_id JOIN dbo.employees v ON v.id=i.reviewer_id
  WHERE e.company_id<>r.company_id OR v.company_id<>r.company_id OR (d.id IS NULL AND r.state<>''DRAFT'') OR (r.kind=''PEER'' AND i.perspective<>''PEER''))
  THROW 56968,''Feedback people must belong to the round company.'',1;
END');
EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_feedback_summary_immutable ON dbo.feedback_summaries AFTER UPDATE,DELETE AS
BEGIN
 IF EXISTS(SELECT 1 FROM deleted) THROW 56969,''Released summaries are immutable.'',1;
END');
EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_feedback_summary_release_guard ON dbo.feedback_summaries AFTER INSERT AS
BEGIN
 SET NOCOUNT ON;
 IF EXISTS(SELECT 1 FROM inserted i JOIN dbo.feedback_rounds r ON r.id=i.round_id
  WHERE r.state<>''OPEN'' OR NOT EXISTS(SELECT 1 FROM dbo.feedback_assignments a WHERE a.round_id=i.round_id AND a.employee_id=i.employee_id)
  OR EXISTS(SELECT 1 FROM dbo.feedback_assignments a WHERE a.round_id=i.round_id AND a.employee_id=i.employee_id AND a.submitted_at IS NULL)
  OR NOT EXISTS(SELECT 1 FROM dbo.feedback_assignments a WHERE a.round_id=i.round_id AND a.employee_id=i.employee_id AND a.submitted_at IS NOT NULL GROUP BY a.perspective HAVING COUNT(*)>=3)
  OR NOT EXISTS(SELECT 1 FROM dbo.users u JOIN dbo.employees e ON e.id=u.employee_id WHERE u.id=i.released_by AND e.company_id=r.company_id AND e.is_active=1 AND e.deleted_at IS NULL AND u.is_active=1 AND u.deleted_at IS NULL AND u.locked_at IS NULL
    AND NOT EXISTS(SELECT 1 FROM dbo.feedback_assignments a WHERE a.round_id=i.round_id AND (a.employee_id=e.id OR a.reviewer_id=e.id))))
  THROW 56976,''Feedback release requires completed responses and independent HR.'',1;
END');
/* Keep all IDs and existing grants. No automatic permission broadening.
   Existing company permission rows control the implemented pages. */
UPDATE dbo.modules SET module_name=N'Feedback' WHERE module_code='APPRAISAL_PEER_REVIEWS' AND deleted_at IS NULL;
UPDATE dbo.modules SET module_name=N'Assigned Reviews',workspace_scope='COMPANY',data_scope='SELF',supports_edit=1
 WHERE module_code='ASSIGNED_PEER_REVIEWS' AND deleted_at IS NULL;
UPDATE dbo.modules SET workspace_scope='COMPANY',data_scope='SELF',supports_edit=1
 WHERE module_code='ASSIGNED_360_REVIEWS' AND deleted_at IS NULL;
UPDATE dbo.modules SET module_name=N'360° Appraisal',route_slug='appraisal-360',workspace_scope='COMPANY',data_scope='COMPANY',is_sensitive=1,supports_create=1,supports_edit=1,supports_approve=1
 WHERE module_code='APPRAISAL_360' AND deleted_at IS NULL;
COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
