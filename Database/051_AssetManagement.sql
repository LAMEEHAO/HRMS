-- Asset-only installation. Re-running preserves administrator changes and soft-deleted modules.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME() <> 'HRMS' THROW 55200, 'Run this migration against HRMS.', 1;
BEGIN TRANSACTION;
IF OBJECT_ID('dbo.seq_asset_codes','SO') IS NULL EXEC('CREATE SEQUENCE dbo.seq_asset_codes AS bigint START WITH 1 INCREMENT BY 1');
IF OBJECT_ID('dbo.asset_categories','U') IS NULL
CREATE TABLE dbo.asset_categories(
 id bigint IDENTITY PRIMARY KEY, company_id bigint NOT NULL REFERENCES dbo.companies(id),
 name nvarchar(100) NOT NULL, is_active bit NOT NULL DEFAULT 1, created_at datetimeoffset NOT NULL,
 deleted_at datetimeoffset NULL, row_version rowversion NOT NULL
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.asset_categories') AND name='UX_asset_category_name')
CREATE UNIQUE INDEX UX_asset_category_name ON dbo.asset_categories(company_id,name) WHERE deleted_at IS NULL;
IF OBJECT_ID('dbo.assets','U') IS NULL
CREATE TABLE dbo.assets(
 id bigint IDENTITY PRIMARY KEY, company_id bigint NOT NULL REFERENCES dbo.companies(id),
 category_id bigint NOT NULL REFERENCES dbo.asset_categories(id), branch_id bigint NULL REFERENCES dbo.branches(id),
 code nvarchar(40) NOT NULL, name nvarchar(200) NOT NULL, brand nvarchar(100) NULL, model nvarchar(100) NULL,
 serial_number nvarchar(150) NULL, plate_number nvarchar(40) NULL, purchase_date date NULL,
 purchase_cost decimal(18,2) NULL CHECK(purchase_cost>=0), warranty_expiry_date date NULL,
 status nvarchar(30) NOT NULL CHECK(status IN ('AVAILABLE','ASSIGNED','UNDER_MAINTENANCE','DAMAGED','LOST','RETIRED','DISPOSED')),
 notes nvarchar(2000) NULL, created_at datetimeoffset NOT NULL, updated_at datetimeoffset NULL,
 created_by bigint NOT NULL REFERENCES dbo.users(id), deleted_at datetimeoffset NULL, row_version rowversion NOT NULL,
 CONSTRAINT UQ_assets_company_code UNIQUE(company_id,code)
);
IF OBJECT_ID('dbo.asset_assignments','U') IS NULL
CREATE TABLE dbo.asset_assignments(
 id bigint IDENTITY PRIMARY KEY, asset_id bigint NOT NULL REFERENCES dbo.assets(id), employee_id bigint NOT NULL REFERENCES dbo.employees(id),
 assigned_date date NOT NULL, expected_return_date date NULL, issue_condition nvarchar(500) NOT NULL,
 assigned_by bigint NOT NULL REFERENCES dbo.users(id), remarks nvarchar(2000) NULL,
 return_date date NULL, return_condition nvarchar(500) NULL, received_by bigint NULL REFERENCES dbo.users(id), return_remarks nvarchar(2000) NULL,
 row_version rowversion NOT NULL,
 CONSTRAINT CK_asset_assignment_dates CHECK((expected_return_date IS NULL OR expected_return_date>=assigned_date) AND (return_date IS NULL OR return_date>=assigned_date)),
 CONSTRAINT CK_asset_return_complete CHECK((return_date IS NULL AND received_by IS NULL AND return_condition IS NULL) OR (return_date IS NOT NULL AND received_by IS NOT NULL AND return_condition IS NOT NULL))
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.asset_assignments') AND name='UX_asset_active_assignment')
CREATE UNIQUE INDEX UX_asset_active_assignment ON dbo.asset_assignments(asset_id) WHERE return_date IS NULL;
IF OBJECT_ID('dbo.asset_maintenance','U') IS NULL
CREATE TABLE dbo.asset_maintenance(
 id bigint IDENTITY PRIMARY KEY, asset_id bigint NOT NULL REFERENCES dbo.assets(id), type nvarchar(100) NOT NULL,
 description nvarchar(2000) NOT NULL, reported_date date NOT NULL, service_date date NULL, provider nvarchar(200) NULL,
 cost decimal(18,2) NULL CHECK(cost>=0), completion_date date NULL,
 status nvarchar(30) NOT NULL CHECK(status IN ('SCHEDULED','IN_PROGRESS','COMPLETED','CANCELLED')),
 previous_asset_status nvarchar(30) NOT NULL, remarks nvarchar(2000) NULL,
 created_by bigint NOT NULL REFERENCES dbo.users(id), closed_by bigint NULL REFERENCES dbo.users(id), row_version rowversion NOT NULL,
 CONSTRAINT CK_asset_maintenance_dates CHECK((service_date IS NULL OR service_date>=reported_date) AND (completion_date IS NULL OR completion_date>=reported_date))
);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.asset_maintenance') AND name='UX_asset_open_maintenance')
CREATE UNIQUE INDEX UX_asset_open_maintenance ON dbo.asset_maintenance(asset_id) WHERE status IN ('SCHEDULED','IN_PROGRESS');
IF NOT EXISTS(SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key='ASSET_MANAGEMENT_V1')
BEGIN
 DECLARE @group bigint;
 IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='ASSET_MANAGEMENT')
 INSERT dbo.modules(module_code,module_name,parent_module_id,sort_order,is_active,created_at,module_type,icon_key,supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope)
 SELECT 'ASSET_MANAGEMENT','Asset Management',NULL,COALESCE(MAX(sort_order),0)+1,1,SYSDATETIMEOFFSET(),'GROUP','briefcase',0,0,0,0,0,0,1,'COMPANY','COMPANY' FROM dbo.modules WHERE parent_module_id IS NULL;
 SELECT @group=id FROM dbo.modules WHERE module_code='ASSET_MANAGEMENT' AND deleted_at IS NULL;
 IF @group IS NULL THROW 55201,'Asset Management module is deleted. Resolve its metadata before installation.',1;
 DECLARE @pages TABLE(code varchar(60),name nvarchar(100),slug varchar(100),sort int,scope varchar(20),can_create bit,can_edit bit,can_delete bit);
 INSERT @pages VALUES
 ('ASSET_DASHBOARD','Asset Dashboard','asset-dashboard',1,'COMPANY',0,0,0),
 ('ASSET_INVENTORY','Assets','assets',2,'COMPANY',1,1,1),
 ('ASSET_ASSIGNMENTS','Assignments & Returns','asset-assignments',3,'COMPANY',1,1,0),
 ('ASSET_MAINTENANCE','Maintenance','asset-maintenance',4,'COMPANY',1,1,0),
 ('ASSET_SETUP','Asset Setup','asset-setup',5,'COMPANY',1,1,1),
 ('ASSET_SELF','My Assets','my-assets',6,'SELF',0,0,0),
 ('ASSET_TEAM','Team Assets','team-assets',7,'TEAM',0,0,0);
 INSERT dbo.modules(module_code,module_name,parent_module_id,sort_order,is_active,created_at,module_type,route_slug,supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope)
 SELECT p.code,p.name,@group,p.sort,1,SYSDATETIMEOFFSET(),'PAGE',p.slug,p.can_create,p.can_edit,p.can_delete,0,0,0,1,'COMPANY',p.scope FROM @pages p WHERE NOT EXISTS(SELECT 1 FROM dbo.modules m WHERE m.module_code=p.code);
 DECLARE @scopes TABLE(company_id bigint NULL);
 INSERT @scopes VALUES(NULL);
 INSERT @scopes SELECT id FROM dbo.companies WHERE deleted_at IS NULL;
 INSERT dbo.role_module_permissions(company_id,role_id,module_id,can_view,can_create,can_edit,can_delete,can_approve,can_export,can_view_sensitive)
 SELECT s.company_id,r.id,m.id,1,m.supports_create,m.supports_edit,m.supports_delete,0,0,0
 FROM @scopes s CROSS JOIN dbo.roles r CROSS JOIN dbo.modules m
 WHERE r.deleted_at IS NULL AND m.deleted_at IS NULL AND (m.id=@group OR m.parent_module_id=@group)
 AND ((r.role_code IN ('HR_MANAGER','SUPER_ADMIN') AND m.data_scope='COMPANY')
 OR (r.role_code='EMPLOYEE' AND (m.id=@group OR m.route_slug='my-assets'))
 OR (r.role_code='MANAGER_SUPERVISOR' AND (m.id=@group OR m.route_slug IN ('my-assets','team-assets'))))
 AND NOT EXISTS(SELECT 1 FROM dbo.role_module_permissions p WHERE p.role_id=r.id AND p.module_id=m.id AND (p.company_id=s.company_id OR (p.company_id IS NULL AND s.company_id IS NULL)));
 INSERT dbo.asset_categories(company_id,name,is_active,created_at)
 SELECT c.id,n.name,1,SYSDATETIMEOFFSET() FROM dbo.companies c CROSS JOIN (VALUES(N'Laptop'),(N'Desktop'),(N'Monitor'),(N'Mobile Phone'),(N'Tablet'),(N'Vehicle'),(N'Access Card'),(N'Keys'),(N'Tools'),(N'Equipment'),(N'Other')) n(name)
 WHERE c.deleted_at IS NULL AND NOT EXISTS(SELECT 1 FROM dbo.asset_categories a WHERE a.company_id=c.id AND a.name=n.name);
 INSERT dbo.hrms_setup_versions(version_key) VALUES('ASSET_MANAGEMENT_V1');
END;
COMMIT;
PRINT 'Asset Management schema, modules and initial permissions are ready.';
