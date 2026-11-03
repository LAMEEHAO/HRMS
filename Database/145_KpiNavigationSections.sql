/* Navigation-only grouping. Page IDs, routes, grants and appraisal data are preserved. */
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%' THROW 56400,'Unexpected database.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @lock int;
 EXEC @lock=sys.sp_getapplock @Resource=N'HRMS.KpiNavigationSections',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
 IF @lock<0 THROW 56401,'Navigation migration is busy.',1;
 DECLARE @parent bigint=(SELECT id FROM dbo.modules WHERE module_code='APPRAISAL' AND module_type='GROUP' AND deleted_at IS NULL);
 IF @parent IS NULL THROW 56402,'KPI parent is missing.',1;
 DECLARE @sections TABLE(code varchar(100),label nvarchar(200),ord int);
 INSERT @sections VALUES('APPRAISAL_PLANNING',N'Planning & Setup',10),('APPRAISAL_MY_PERFORMANCE',N'My Performance',20),('APPRAISAL_TEAM_REVIEWS',N'Team Reviews',30),('APPRAISAL_HR_AUDIT',N'HR & Audit',40),('APPRAISAL_PEER_REVIEWS',N'Peer & 360 Reviews (Coming Later)',50);
 IF EXISTS(SELECT 1 FROM dbo.modules m JOIN @sections s ON s.code=m.module_code WHERE m.module_type<>'GROUP' OR m.parent_module_id<>@parent OR m.deleted_at IS NOT NULL) THROW 56403,'Section code collision.',1;
 INSERT dbo.modules(parent_module_id,module_code,module_name,module_type,data_scope,workspace_scope,sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at)
 SELECT @parent,s.code,s.label,'GROUP','COMPANY','COMPANY',s.ord,1,0,1,0,0,0,0,0,SYSDATETIMEOFFSET() FROM @sections s WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=s.code);
 UPDATE m SET module_name=s.label,sort_order=s.ord FROM dbo.modules m JOIN @sections s ON s.code=m.module_code;
 DECLARE @pages TABLE(code varchar(100),section varchar(100),ord int);
 INSERT @pages VALUES
 ('APPRAISAL_CYCLES','APPRAISAL_PLANNING',10),('CORPORATE_KPI','APPRAISAL_PLANNING',20),('SITE_OPERATIONAL_KPI','APPRAISAL_PLANNING',30),
 ('MY_SCORECARD','APPRAISAL_MY_PERFORMANCE',10),('MY_APPRAISAL','APPRAISAL_MY_PERFORMANCE',20),('SELF_ASSESSMENT','APPRAISAL_MY_PERFORMANCE',30),
 ('TEAM_SCORECARDS','APPRAISAL_TEAM_REVIEWS',10),('TEAM_APPRAISALS','APPRAISAL_TEAM_REVIEWS',20),('REVIEW_SUBORDINATES','APPRAISAL_TEAM_REVIEWS',30),
 ('STAFF_SCORECARD','APPRAISAL_HR_AUDIT',10),('APPRAISAL_AUDIT_TRAIL','APPRAISAL_HR_AUDIT',20),
 ('APPRAISAL_360','APPRAISAL_PEER_REVIEWS',10),('ASSIGNED_PEER_REVIEWS','APPRAISAL_PEER_REVIEWS',20),('ASSIGNED_360_REVIEWS','APPRAISAL_PEER_REVIEWS',30);
 UPDATE m SET parent_module_id=s.id,sort_order=p.ord FROM dbo.modules m JOIN @pages p ON p.code=m.module_code JOIN dbo.modules s ON s.module_code=p.section;
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
