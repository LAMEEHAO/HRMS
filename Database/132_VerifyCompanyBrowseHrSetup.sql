SET NOCOUNT ON;
IF (SELECT COUNT(*) FROM dbo.modules m JOIN dbo.modules h ON h.id=m.parent_module_id
 JOIN dbo.modules s ON s.id=h.parent_module_id
 WHERE m.module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES') AND h.module_code='HR_SETUP' AND s.module_code='SYSTEM'
 AND h.is_active=1 AND h.deleted_at IS NULL AND s.is_active=1 AND s.deleted_at IS NULL
 AND m.is_active=1 AND m.deleted_at IS NULL AND m.workspace_scope='SYSTEM' AND m.data_scope='ORGANIZATION'
 AND m.route_slug=CASE m.module_code WHEN 'COMPANY_DIRECTORY' THEN 'company-directory' ELSE 'my-companies' END
 AND m.sort_order=CASE m.module_code WHEN 'MY_COMPANIES' THEN 10 ELSE 11 END
 AND m.supports_create=0 AND m.supports_edit=0 AND m.supports_delete=0 AND m.supports_approve=0 AND m.supports_export=0)<>2
 THROW 55927,'Company browsing pages must be active beneath HR Setup with existing read-only scopes.',1;
SELECT m.module_code,h.module_name AS menu_section,'PASS' AS verification
 FROM dbo.modules m JOIN dbo.modules h ON h.id=m.parent_module_id WHERE m.module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES');
