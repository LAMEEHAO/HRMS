SET NOCOUNT ON;
IF DB_NAME()<>'HRMS' THROW 55210,'Expected HRMS database.',1;
IF OBJECT_ID('dbo.assets') IS NULL OR OBJECT_ID('dbo.asset_categories') IS NULL OR OBJECT_ID('dbo.asset_assignments') IS NULL OR OBJECT_ID('dbo.asset_maintenance') IS NULL
 THROW 55211,'Asset tables are incomplete.',1;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.asset_assignments') AND name='UX_asset_active_assignment' AND is_unique=1)
 THROW 55212,'Active-assignment uniqueness is missing.',1;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.asset_maintenance') AND name='UX_asset_open_maintenance' AND is_unique=1)
 THROW 55213,'Open-maintenance uniqueness is missing.',1;
IF EXISTS(SELECT 1 FROM dbo.assets a JOIN dbo.asset_categories c ON c.id=a.category_id WHERE a.company_id<>c.company_id)
 THROW 55214,'Asset category crosses companies.',1;
IF EXISTS(SELECT 1 FROM dbo.asset_assignments x JOIN dbo.assets a ON a.id=x.asset_id JOIN dbo.employees e ON e.id=x.employee_id WHERE a.company_id<>e.company_id)
 THROW 55215,'Asset assignment crosses companies.',1;
IF EXISTS(SELECT 1 FROM dbo.assets a WHERE a.deleted_at IS NULL AND ((a.status='ASSIGNED' AND NOT EXISTS(SELECT 1 FROM dbo.asset_assignments x WHERE x.asset_id=a.id AND x.return_date IS NULL)) OR (a.status<>'ASSIGNED' AND EXISTS(SELECT 1 FROM dbo.asset_assignments x WHERE x.asset_id=a.id AND x.return_date IS NULL))))
 THROW 55216,'Asset status and active assignment disagree.',1;
IF EXISTS(SELECT 1 FROM dbo.assets a WHERE a.deleted_at IS NULL AND ((a.status='UNDER_MAINTENANCE' AND NOT EXISTS(SELECT 1 FROM dbo.asset_maintenance m WHERE m.asset_id=a.id AND m.status IN ('SCHEDULED','IN_PROGRESS'))) OR (a.status<>'UNDER_MAINTENANCE' AND EXISTS(SELECT 1 FROM dbo.asset_maintenance m WHERE m.asset_id=a.id AND m.status IN ('SCHEDULED','IN_PROGRESS')))))
 THROW 55217,'Asset status and maintenance disagree.',1;
SELECT m.module_name,m.route_slug,m.data_scope,m.sort_order,m.deleted_at,
 (SELECT COUNT(*) FROM dbo.role_module_permissions p WHERE p.module_id=m.id) AS permission_rows
FROM dbo.modules m WHERE m.module_code='ASSET_MANAGEMENT' OR m.parent_module_id=(SELECT id FROM dbo.modules WHERE module_code='ASSET_MANAGEMENT') ORDER BY m.parent_module_id,m.sort_order;
SELECT (SELECT COUNT(*) FROM dbo.assets) AS assets,(SELECT COUNT(*) FROM dbo.asset_categories) AS categories,
 (SELECT COUNT(*) FROM dbo.asset_assignments) AS assignments,(SELECT COUNT(*) FROM dbo.asset_maintenance) AS maintenance_records;
PRINT 'Asset schema, company boundaries and lifecycle invariants verified.';
