/* SELECT-only post-deployment verification. Does not grant access or change data. */
SET NOCOUNT ON;
DECLARE @expected TABLE(code varchar(100),slug varchar(150),parent varchar(100));
INSERT @expected VALUES
 ('SYSTEM_AUDIT_TRAIL','system-audit-trail','SYSTEM'),('EMPLOYEE_AUDIT_TRAIL','employee-audit-trail','EMPLOYEE'),
 ('RECRUITMENT_AUDIT_TRAIL','recruitment-audit-trail','RECRUITMENT'),('ASSET_AUDIT_TRAIL','asset-audit-trail','ASSET_MANAGEMENT'),
 ('PAYSLIP_CLAIMS_AUDIT_TRAIL','payslip-claims-audit-trail','PAYSLIP'),('LEAVE_SETUP_AUDIT','leave-setup-audit','LEAVE'),('PAYROLL_AUDIT','payroll-audit','PAYROLL');
SELECT e.code,e.slug,e.parent,m.id,m.module_name,m.is_active,m.deleted_at,p.module_code AS actual_parent,
 m.module_type,m.workspace_scope,m.data_scope,m.is_sensitive,m.supports_create,m.supports_edit,m.supports_delete,m.supports_approve,m.supports_export,
 CASE WHEN m.id IS NOT NULL AND m.module_name=N'Audit Trail' AND m.module_type='PAGE' AND m.is_active=1 AND m.deleted_at IS NULL
   AND (p.module_code=e.parent OR (((e.code='ASSET_AUDIT_TRAIL' AND p.module_code='ASSET_OFFBOARDING_AUDIT')
           OR (e.code='LEAVE_SETUP_AUDIT' AND p.module_code='LEAVE_SETTINGS')
           OR (e.code='PAYSLIP_CLAIMS_AUDIT_TRAIL' AND p.module_code='PAYSLIP_SETTINGS'))
       AND EXISTS (SELECT 1 FROM dbo.modules parent WHERE parent.id=p.parent_module_id AND parent.module_code=e.parent)))
   AND m.workspace_scope='COMPANY' AND m.data_scope='COMPANY' AND m.is_sensitive=1
   AND m.supports_create=0 AND m.supports_edit=0 AND m.supports_delete=0 AND m.supports_approve=0 AND m.supports_export=0 THEN 'PASS' ELSE 'FAIL' END AS verification
FROM @expected e LEFT JOIN dbo.modules m ON m.module_code=e.code AND m.route_slug=e.slug LEFT JOIN dbo.modules p ON p.id=m.parent_module_id;
SELECT m.module_code,p.id AS permission_id,p.company_id,r.role_code,p.can_view,p.can_view_sensitive
FROM dbo.modules m JOIN @expected e ON e.code=m.module_code JOIN dbo.role_module_permissions p ON p.module_id=m.id
JOIN dbo.roles r ON r.id=p.role_id ORDER BY m.module_code,p.company_id,r.role_code;
SELECT route_slug,COUNT(*) AS registrations FROM dbo.modules WHERE route_slug IN(SELECT slug FROM @expected)
GROUP BY route_slug HAVING COUNT(*)<>1;
