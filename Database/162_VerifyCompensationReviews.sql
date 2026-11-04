SET NOCOUNT ON;
IF OBJECT_ID('dbo.compensation_reviews','U') IS NULL THROW 56610,'Compensation table missing.',1;
IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.compensation_reviews') AND is_unique=1 AND has_filter=1)<>2 THROW 56611,'Evidence uniqueness indexes missing.',1;
IF EXISTS(SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.compensation_reviews') AND (is_disabled=1 OR is_not_trusted=1)) THROW 56612,'Compensation foreign keys must be trusted.',1;
IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='COMPENSATION_REVIEWS' AND route_slug='compensation-reviews' AND workspace_scope='COMPANY' AND data_scope='COMPANY' AND is_sensitive=1) THROW 56613,'Compensation module missing.',1;
IF EXISTS(SELECT 1 FROM dbo.compensation_reviews r JOIN dbo.employees e ON e.id=r.EmployeeId WHERE e.company_id<>r.CompanyId) THROW 56614,'Cross-company employee reference.',1;
SELECT N'Compensation review schema verified. No salary changes or permission grants applied.' AS Result;
