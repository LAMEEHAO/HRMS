SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%' THROW 56959,'Unexpected task calendar database.',1;
IF OBJECT_ID('dbo.appraisal_review_versions','U') IS NULL THROW 56960,'Install the KPI appraisal workflow first.',1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.appraisal_tasks','U') IS NULL
BEGIN
 CREATE TABLE dbo.appraisal_tasks(
  Id bigint IDENTITY PRIMARY KEY, CompanyId bigint NOT NULL REFERENCES dbo.companies(id),
  EmployeeId bigint NOT NULL REFERENCES dbo.employees(id), AssignerId bigint NULL REFERENCES dbo.employees(id),
  CycleId bigint NULL REFERENCES dbo.appraisal_cycles(id), GoalId bigint NULL REFERENCES dbo.appraisal_goals(id),
  Title nvarchar(200) NOT NULL, Description nvarchar(max) NOT NULL, Status nvarchar(20) NOT NULL,
  Priority nvarchar(12) NOT NULL, StartDate date NOT NULL, OriginalDue date NOT NULL, DueDate date NOT NULL,
  CreatedBy bigint NOT NULL, RequestId uniqueidentifier NOT NULL, Occurrence int NOT NULL,
  ChangedAt datetimeoffset NOT NULL, Weight int NOT NULL CHECK(Weight BETWEEN 1 AND 100), Quality int NULL CHECK(Quality BETWEEN 1 AND 5),
  FirstSubmittedAt datetimeoffset NULL, SubmittedOnTime bit NULL, SeriesId uniqueidentifier NULL,
  DueSoonSent bit NOT NULL, OverdueSent bit NOT NULL, Version rowversion NOT NULL,
  CHECK(DueDate >= OriginalDue AND OriginalDue >= StartDate),
  CHECK(Status IN ('TODO','IN_PROGRESS','SUBMITTED','APPROVED','RETURNED','CANCELLED')),
  CHECK((AssignerId IS NULL AND CycleId IS NULL AND GoalId IS NULL) OR (AssignerId IS NOT NULL AND CycleId IS NOT NULL AND AssignerId<>EmployeeId))
 );
 CREATE UNIQUE INDEX UX_AppraisalTasks_Request ON dbo.appraisal_tasks(CompanyId, CreatedBy, RequestId, EmployeeId, Occurrence);
 CREATE INDEX IX_AppraisalTasks_Calendar ON dbo.appraisal_tasks(CompanyId, EmployeeId, DueDate);
 CREATE INDEX IX_AppraisalTasks_Scoring ON dbo.appraisal_tasks(CycleId, EmployeeId);
 CREATE INDEX IX_AppraisalTasks_Reminders ON dbo.appraisal_tasks(Status, DueDate) INCLUDE (AssignerId, DueSoonSent, OverdueSent);
 CREATE TABLE dbo.appraisal_task_files(
  Id bigint IDENTITY PRIMARY KEY, AppraisalTaskId bigint NOT NULL REFERENCES dbo.appraisal_tasks(Id),
  Name nvarchar(150) NOT NULL, Submission bit NOT NULL, Data varbinary(max) NOT NULL
 );
 CREATE INDEX IX_AppraisalTaskFiles_Task ON dbo.appraisal_task_files(AppraisalTaskId);
 CREATE TABLE dbo.appraisal_task_comments(
  Id bigint IDENTITY PRIMARY KEY, AppraisalTaskId bigint NOT NULL REFERENCES dbo.appraisal_tasks(Id),
  AuthorId bigint NOT NULL REFERENCES dbo.employees(id), CreatedAt datetimeoffset NOT NULL, Text nvarchar(4000) NOT NULL
 );
 CREATE INDEX IX_AppraisalTaskComments_Task ON dbo.appraisal_task_comments(AppraisalTaskId);
 CREATE TABLE dbo.appraisal_task_policies(
  CycleId bigint PRIMARY KEY REFERENCES dbo.appraisal_cycles(id), Completion int NOT NULL, OnTime int NOT NULL,
  Quality int NOT NULL, Contribution int NOT NULL CHECK(Contribution BETWEEN 0 AND 100), Version rowversion NOT NULL,
  CHECK(Completion BETWEEN 0 AND 100 AND OnTime BETWEEN 0 AND 100 AND Quality BETWEEN 0 AND 100 AND Completion+OnTime+Quality=100)
 );
END;
DECLARE @pages TABLE(code varchar(100), slug varchar(100), label nvarchar(200), parent varchar(100), scope varchar(20), source varchar(100), guidance nvarchar(300));
INSERT @pages VALUES
 ('MY_TASKS','my-tasks',N'My Tasks','SPACE_PERFORMANCE','SELF','MY_SCORECARD',N'Plan personal to-dos, follow appraisal milestones and submit assigned work.'),
 ('TEAM_TASKS','team-tasks',N'Team Tasks','TEAM_PERFORMANCE','TEAM','TEAM_SCORECARDS',N'Assign work within your reporting line, share materials and review submissions.');
IF EXISTS(SELECT 1 FROM @pages p WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=p.parent AND m.deleted_at IS NULL))
 THROW 56961,'Install the My Space and My Team navigation before the task calendar.',1;
IF EXISTS(SELECT 1 FROM @pages p JOIN dbo.modules m ON m.module_code=p.code WHERE m.route_slug<>p.slug OR m.deleted_at IS NOT NULL)
 THROW 56962,'Task calendar module code already exists.',1;
DECLARE @created TABLE(id bigint, code varchar(100));
INSERT dbo.modules(module_code,module_name,module_type,description,data_scope,workspace_scope,parent_module_id,sort_order,route_slug,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at)
OUTPUT inserted.id,inserted.module_code INTO @created
SELECT d.code,d.label,'PAGE',d.guidance,d.scope,'COMPANY',p.id,40,d.slug,1,0,1,1,1,0,CASE WHEN d.scope='TEAM' THEN 1 ELSE 0 END,0,SYSDATETIMEOFFSET()
FROM @pages d JOIN dbo.modules p ON p.module_code=d.parent
WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=d.code);
INSERT dbo.role_module_permissions(company_id,role_id,module_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
SELECT g.company_id,g.role_id,c.id,1,
 CASE WHEN g.can_edit=1 THEN 1 ELSE 0 END,g.can_edit,0,
 CASE WHEN d.scope='TEAM' THEN g.can_approve ELSE 0 END,0,0
FROM @created c JOIN @pages d ON c.code=d.code JOIN dbo.modules m ON m.module_code=d.source
JOIN dbo.role_module_permissions g ON g.module_id=m.id WHERE g.can_view=1;
COMMIT;
