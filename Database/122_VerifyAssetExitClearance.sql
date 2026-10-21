/* Read-only verification after 121_AssetExitClearance.sql. */
SET NOCOUNT ON;
IF (SELECT COUNT(*) FROM dbo.modules WHERE module_code='ASSET_EXIT_CLEARANCE' AND route_slug='asset-exit-clearance' AND is_active=1 AND deleted_at IS NULL
    AND supports_create=1 AND supports_edit=1 AND supports_approve=1 AND supports_delete=0 AND supports_export=0 AND workspace_scope='COMPANY' AND data_scope='COMPANY')<>1
    THROW 55620,'Exit Clearance menu validation failed.',1;
IF OBJECT_ID('dbo.asset_exit_clearances','U') IS NULL OR OBJECT_ID('dbo.asset_exit_clearance_items','U') IS NULL
    THROW 55621,'Exit Clearance schema is missing.',1;
IF EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.asset_exit_clearances'),OBJECT_ID('dbo.asset_exit_clearance_items')) AND (is_disabled=1 OR is_not_trusted=1 OR delete_referential_action<>0))
    THROW 55622,'Clearance relationships must be trusted, enabled and non-cascading.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.asset_exit_clearances'),OBJECT_ID('dbo.asset_exit_clearance_items')))<>7
    THROW 55624,'Expected seven clearance relationships.',1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id IN(OBJECT_ID('dbo.asset_exit_clearances'),OBJECT_ID('dbo.asset_exit_clearance_items')) AND is_disabled=0 AND is_not_trusted=0)<>4
    THROW 55625,'Clearance integrity constraints are missing or disabled.',1;
IF EXISTS(SELECT 1 FROM dbo.asset_exit_clearances c JOIN dbo.employee_exits x ON x.id=c.employee_exit_id JOIN dbo.employees e ON e.id=x.employee_id WHERE c.company_id<>e.company_id)
    THROW 55623,'A clearance company does not match its employee.',1;
SELECT module_code,module_name,route_slug,supports_create,supports_edit,supports_approve FROM dbo.modules WHERE module_code='ASSET_EXIT_CLEARANCE';
SELECT 'asset_exit_clearances' AS table_name,COUNT_BIG(*) AS row_count FROM dbo.asset_exit_clearances
UNION ALL SELECT 'asset_exit_clearance_items',COUNT_BIG(*) FROM dbo.asset_exit_clearance_items;
