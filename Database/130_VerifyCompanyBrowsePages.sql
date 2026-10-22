/* Read-only verification. Directory View grants are deliberately not required/seeded. */
SET NOCOUNT ON;
IF (SELECT COUNT(*) FROM dbo.modules m JOIN dbo.modules p ON p.id=m.parent_module_id
    WHERE m.module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES') AND p.module_code IN ('SYSTEM','HR_SETUP')
      AND (p.module_code='SYSTEM' OR EXISTS(SELECT 1 FROM dbo.modules root WHERE root.id=p.parent_module_id AND root.module_code='SYSTEM' AND root.is_active=1 AND root.deleted_at IS NULL))
      AND p.module_type='GROUP' AND p.is_active=1 AND p.deleted_at IS NULL
      AND m.route_slug=CASE m.module_code WHEN 'COMPANY_DIRECTORY' THEN 'company-directory' ELSE 'my-companies' END
      AND m.module_type='PAGE' AND m.workspace_scope='SYSTEM' AND m.data_scope='ORGANIZATION'
      AND m.is_active=1 AND m.deleted_at IS NULL AND m.supports_create=0 AND m.supports_edit=0
      AND m.supports_delete=0 AND m.supports_approve=0 AND m.supports_export=0 AND m.is_sensitive=0)<>2
    THROW 55907,'Company browsing pages are missing or conflict with their read-only registration.',1;
SELECT module_code,module_name,route_slug,'PASS' AS verification FROM dbo.modules WHERE module_code IN ('COMPANY_DIRECTORY','MY_COMPANIES');
