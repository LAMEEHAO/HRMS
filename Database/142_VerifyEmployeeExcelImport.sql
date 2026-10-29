SET NOCOUNT ON;
IF OBJECT_ID('dbo.employee_import_batches','U') IS NULL THROW 56252,'Run migration 141 first.',1;
IF (SELECT COUNT(*) FROM sys.columns WHERE object_id=OBJECT_ID('dbo.employee_import_batches') AND name IN
 ('id','company_id','requested_by','created_at','expires_at','completed_at','status','row_count','protected_payload','results_json','row_version'))<>11
 THROW 56253,'Employee import staging columns are incomplete.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.employee_import_batches') AND delete_referential_action=0 AND is_disabled=0)<>2
 THROW 56254,'Employee import references must not cascade delete.',1;
IF NOT EXISTS(SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.employee_import_batches') AND name='row_version' AND system_type_id=189)
 OR (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.employee_import_batches') AND name IN('IX_employee_import_batches_owner','IX_employee_import_batches_expiry') AND is_disabled=0)<>2
 THROW 56256,'Employee import concurrency or lookup indexes are incomplete.',1;
IF EXISTS(SELECT 1 FROM dbo.employee_import_batches WHERE row_count NOT BETWEEN 1 AND 100 OR expires_at<=created_at
 OR (status IN(N'Completed',N'Cancelled',N'Expired') AND protected_payload IS NOT NULL))
 THROW 56255,'Employee import lifecycle invariant failed.',1;
PRINT 'Employee import schema and lifecycle verification passed.';
