SET NOCOUNT ON;
IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='HIRING_REQUESTS') THROW 55251,'Hiring Requests metadata missing.',1;
IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='MY_INTERVIEWS') THROW 55252,'My Interviews metadata missing.',1;
IF EXISTS(SELECT route_slug FROM dbo.modules WHERE deleted_at IS NULL AND route_slug IS NOT NULL GROUP BY route_slug HAVING COUNT(*)>1) THROW 55253,'Duplicate active navigation route.',1;
SELECT module_code,module_name,route_slug,data_scope,is_active,deleted_at FROM dbo.modules WHERE module_code IN('HIRING_REQUESTS','MY_INTERVIEWS','JOB_VACANCIES');
