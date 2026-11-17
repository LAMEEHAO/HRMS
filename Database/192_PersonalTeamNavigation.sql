/* Navigation metadata only. Preserve page IDs, routes, scopes, capabilities and grants.
   Run after existing module migrations; safe to repeat. No archived page is restored. */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF DB_NAME()<>'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%' THROW 56920,'Unexpected database.',1;
IF ISNULL(TRY_CONVERT(int,SESSION_CONTEXT(N'ApprovePersonalTeamNavigation')),0)<>1 THROW 56921,'Navigation update approval required.',1;
BEGIN TRANSACTION;
DECLARE @groups TABLE(code varchar(100),label nvarchar(200),parent varchar(100),icon varchar(50),ord int);
INSERT @groups VALUES
(N'MY_SPACE',N'My Space',NULL,N'people',0),
(N'MY_TEAM',N'My Team',NULL,N'people',1),
(N'SPACE_PROFILE',N'Profile and documents',N'MY_SPACE',NULL,10),
(N'SPACE_TIME_PAY',N'Time and pay',N'MY_SPACE',NULL,20),
(N'SPACE_PERFORMANCE',N'Performance',N'MY_SPACE',NULL,30),
(N'SPACE_LEARNING',N'Learning',N'MY_SPACE',NULL,40),
(N'SPACE_ASSETS',N'Assets',N'MY_SPACE',NULL,50),
(N'SPACE_ASSIGNED',N'Assigned work',N'MY_SPACE',NULL,60),
(N'SPACE_APPROVALS',N'Approvals',N'MY_SPACE',NULL,70),
(N'TEAM_PEOPLE',N'People',N'MY_TEAM',NULL,10),
(N'TEAM_TIME',N'Time and requests',N'MY_TEAM',NULL,20),
(N'TEAM_PERFORMANCE',N'Performance',N'MY_TEAM',NULL,30),
(N'TEAM_LEARNING',N'Learning',N'MY_TEAM',NULL,40),
(N'TEAM_ASSETS',N'Assets',N'MY_TEAM',NULL,50);
IF EXISTS(SELECT 1 FROM dbo.modules m JOIN @groups g ON g.code=m.module_code WHERE m.module_type<>'GROUP' OR m.deleted_at IS NOT NULL)
 THROW 56922,'Workspace group collision; review existing catalogue.',1;
INSERT dbo.modules(module_code,module_name,module_type,data_scope,workspace_scope,sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,icon_key,created_at)
SELECT code,label,'GROUP','COMPANY','COMPANY',ord,1,0,1,0,0,0,0,0,icon,SYSDATETIMEOFFSET()
FROM @groups g WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=g.code);
UPDATE m SET module_name=g.label,parent_module_id=p.id,sort_order=g.ord,icon_key=COALESCE(g.icon,m.icon_key),updated_at=SYSDATETIMEOFFSET()
FROM dbo.modules m JOIN @groups g ON g.code=m.module_code LEFT JOIN dbo.modules p ON p.module_code=g.parent AND p.deleted_at IS NULL;
DECLARE @moves TABLE(code varchar(100),parent varchar(100),ord int);
INSERT @moves VALUES
(N'MY_PROFILE',N'SPACE_PROFILE',10),
(N'SELF_SERVICE',N'SPACE_PROFILE',20),
(N'MY_COMPANIES',N'SPACE_PROFILE',30),
(N'MY_LEAVE',N'SPACE_TIME_PAY',10),
(N'MY_PAYROLL',N'SPACE_TIME_PAY',20),
(N'MY_PAYSLIP',N'SPACE_TIME_PAY',30),
(N'ALLOWANCE_DEDUCTION',N'SPACE_TIME_PAY',40),
(N'OVERTIME_CLAIM',N'SPACE_TIME_PAY',50),
(N'MY_CLAIMS',N'SPACE_TIME_PAY',60),
(N'HOLIDAY_CALENDAR',N'SPACE_TIME_PAY',70),
(N'MY_SCORECARD',N'SPACE_PERFORMANCE',10),
(N'MY_APPRAISAL',N'SPACE_PERFORMANCE',20),
(N'SELF_ASSESSMENT',N'SPACE_PERFORMANCE',30),
(N'MY_TRAINING',N'SPACE_LEARNING',10),
(N'COURSE_CATALOGUE',N'SPACE_LEARNING',20),
(N'ASSET_SELF',N'SPACE_ASSETS',10),
(N'MY_INTERVIEWS',N'SPACE_ASSIGNED',10),
(N'ASSIGNED_PEER_REVIEWS',N'SPACE_ASSIGNED',20),
(N'ASSIGNED_360_REVIEWS',N'SPACE_ASSIGNED',30),
(N'MY_APPROVAL',N'SPACE_APPROVALS',10),
(N'TEAM_EMPLOYEE_LIST',N'TEAM_PEOPLE',10),
(N'TEAM_EMPLOYMENT_INFORMATION',N'TEAM_PEOPLE',20),
(N'TEAM_CONTACT_INFORMATION',N'TEAM_PEOPLE',30),
(N'TEAM_ASSIGNMENT_HISTORY',N'TEAM_PEOPLE',40),
(N'TEAM_LEAVE',N'TEAM_TIME',10),
(N'TEAM_SCORECARDS',N'TEAM_PERFORMANCE',10),
(N'TEAM_APPRAISALS',N'TEAM_PERFORMANCE',20),
(N'REVIEW_SUBORDINATES',N'TEAM_PERFORMANCE',30),
(N'TEAM_TRAINING',N'TEAM_LEARNING',10),
(N'ASSET_TEAM',N'TEAM_ASSETS',10);
-- Only active entries move. Disabled/archived entries keep their existing effective access.
UPDATE m SET parent_module_id=p.id,sort_order=v.ord,updated_at=SYSDATETIMEOFFSET()
FROM dbo.modules m JOIN @moves v ON v.code=m.module_code JOIN dbo.modules p ON p.module_code=v.parent AND p.deleted_at IS NULL
WHERE m.deleted_at IS NULL AND m.is_active=1;
-- Empty former sections are containers only; do not archive or rewrite page history.
UPDATE m SET is_active=0,updated_at=SYSDATETIMEOFFSET() FROM dbo.modules m
WHERE m.module_code IN('APPRAISAL_MY_PERFORMANCE','APPRAISAL_TEAM_REVIEWS')
AND NOT EXISTS(SELECT 1 FROM dbo.modules c WHERE c.parent_module_id=m.id AND c.deleted_at IS NULL AND c.is_active=1);
COMMIT;
