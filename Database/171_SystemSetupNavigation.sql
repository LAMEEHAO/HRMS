/* Display metadata only: preserve page IDs, routes, scopes and permission rows. */
SET NOCOUNT ON; SET XACT_ABORT ON;
IF DB_NAME()<>'HRMS' AND DB_NAME() NOT LIKE 'HRMS[_]Tests[_]%' THROW 56910,'Unexpected database.',1;
IF ISNULL(TRY_CONVERT(int,SESSION_CONTEXT(N'ApproveSystemSetupNavigation')),0)<>1 THROW 56911,'Navigation update approval required.',1;
BEGIN TRANSACTION;
DECLARE @parent bigint=(SELECT parent_module_id FROM dbo.modules WHERE module_code='IT_SETUP' AND module_type='GROUP' AND deleted_at IS NULL);
IF @parent IS NULL THROW 56912,'IT Setup container missing.',1;
DECLARE @groups TABLE(code varchar(100),label nvarchar(200),ord int);
INSERT @groups VALUES('SYSTEM_COMPANY_ADMIN',N'Current Company Administration',3),('SYSTEM_CONFIGURATION',N'System Configuration',4);
IF EXISTS(SELECT 1 FROM dbo.modules m JOIN @groups g ON g.code=m.module_code WHERE m.module_type<>'GROUP' OR m.parent_module_id<>@parent OR m.deleted_at IS NOT NULL) THROW 56913,'Navigation group collision.',1;
INSERT dbo.modules(parent_module_id,module_code,module_name,module_type,data_scope,workspace_scope,sort_order,is_active,is_sensitive,is_system,supports_create,supports_edit,supports_delete,supports_approve,supports_export,created_at)
SELECT @parent,code,label,'GROUP','COMPANY','SYSTEM',ord,1,0,1,0,0,0,0,0,SYSDATETIMEOFFSET() FROM @groups g WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=g.code);
UPDATE dbo.modules SET module_name=N'Platform Administration' WHERE module_code='IT_SETUP';
UPDATE dbo.modules SET sort_order=5 WHERE module_code='HR_SETUP' AND parent_module_id=@parent;
DECLARE @pages TABLE(code varchar(100),label nvarchar(200),section varchar(100),ord int,help nvarchar(500));
INSERT @pages VALUES
('MODULE_SETUP',N'Modules','IT_SETUP',10,N'Configure the shared menu catalog and supported actions.'),
('USER_GROUP_SETUP',N'User Groups','IT_SETUP',20,N'Define shared user group names; assign permissions and members separately.'),
('ACCESS_RIGHT_SETUP',N'Platform Permissions','IT_SETUP',30,N'Configure each group''s permissions for global functions.'),
('USER_ACCESS_GROUP_SETUP',N'Platform Members','IT_SETUP',40,N'Assign users to groups for global functions.'),
('COMPANY_ACCESS_RIGHT_SETUP',N'Company Permissions','SYSTEM_COMPANY_ADMIN',10,N'Configure group permissions in the selected company.'),
('COMPANY_USER_ACCESS_GROUP_SETUP',N'Company Group Members','SYSTEM_COMPANY_ADMIN',20,N'Assign users to groups within the selected company.'),
('COMPANY_COMPANY_ACCESS_SETUP',N'Company Access','SYSTEM_COMPANY_ADMIN',30,N'Control which users can enter the selected company.'),
('SYSTEM_PARAMETER_GLOBAL',N'Global Settings','SYSTEM_CONFIGURATION',10,N'Configure shared system parameters.'),
('SYSTEM_PARAMETER_COMPANY',N'Company Settings','SYSTEM_CONFIGURATION',20,N'Configure parameters for the selected company.'),
('EMAIL_TEMPLATES',N'Global Email Templates','SYSTEM_CONFIGURATION',30,N'Edit default email wording shared by companies.'),
('EMAIL_TEMPLATES_COMPANY',N'Company Email Templates','SYSTEM_CONFIGURATION',40,N'Override email wording for the selected company; otherwise use global wording.');
UPDATE m SET module_name=p.label,parent_module_id=s.id,sort_order=p.ord,description=p.help,updated_at=SYSDATETIMEOFFSET()
FROM dbo.modules m JOIN @pages p ON p.code=m.module_code JOIN dbo.modules s ON s.module_code=p.section;
COMMIT;
