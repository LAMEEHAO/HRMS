/* DEVELOPMENT FIRST. Run manually only after separate database deployment approval.
   In the SAME connection, explicitly set:
     EXEC sys.sp_set_session_context @key=N'ApproveModuleAuditTrailNavigation', @value=1;
   Five new menus; reuse Leave/Payroll identities. No grants, audit rows or business records are changed.
   KPI/LMS deferred. Not invoked by startup. Restart the app after approved deployment to clear menu caches. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF ISNULL(TRY_CONVERT(bit, SESSION_CONTEXT(N'ApproveModuleAuditTrailNavigation')),0) <> 1
    THROW 55500, 'Separate approval required: set ApproveModuleAuditTrailNavigation in this connection.', 1;
IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 55501, 'Unexpected database. Stop and verify the intended deployment target.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @now datetimeoffset=SYSDATETIMEOFFSET();
    DECLARE @permissions nvarchar(max)=(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES);
    DECLARE @menus TABLE(code varchar(100), slug varchar(150), parent varchar(100), reused bit);
    INSERT @menus VALUES
      ('SYSTEM_AUDIT_TRAIL','system-audit-trail','SYSTEM',0),
      ('EMPLOYEE_AUDIT_TRAIL','employee-audit-trail','EMPLOYEE',0),
      ('RECRUITMENT_AUDIT_TRAIL','recruitment-audit-trail','RECRUITMENT',0),
      ('ASSET_AUDIT_TRAIL','asset-audit-trail','ASSET_MANAGEMENT',0),
      ('PAYSLIP_CLAIMS_AUDIT_TRAIL','payslip-claims-audit-trail','PAYSLIP',0),
      ('LEAVE_SETUP_AUDIT','leave-setup-audit','LEAVE',1),
      ('PAYROLL_AUDIT','payroll-audit','PAYROLL',1);
    IF EXISTS(SELECT 1 FROM @menus s WHERE
       (SELECT COUNT(*) FROM dbo.modules WITH (UPDLOCK,HOLDLOCK) WHERE module_code=s.parent AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL)<>1)
        THROW 55502, 'An active unique parent group is missing. No changes applied.', 1;
    IF EXISTS(SELECT 1 FROM @menus s WHERE
       (SELECT COUNT(*) FROM dbo.modules WITH (UPDLOCK,HOLDLOCK) WHERE module_code=s.code)>1
       OR (SELECT COUNT(*) FROM dbo.modules WITH (UPDLOCK,HOLDLOCK) WHERE route_slug=s.slug)>1)
        THROW 55503, 'Duplicate audit code/route registrations exist. Review manually.', 1;
    IF EXISTS(SELECT 1 FROM @menus s JOIN dbo.modules m WITH (UPDLOCK,HOLDLOCK) ON m.module_code=s.code OR m.route_slug=s.slug
       JOIN dbo.modules p ON p.module_code=s.parent
       WHERE m.module_code<>s.code OR ISNULL(m.route_slug,'')<>s.slug OR m.parent_module_id IS NULL
         OR (m.parent_module_id<>p.id AND NOT (s.code='ASSET_AUDIT_TRAIL' AND EXISTS (
             SELECT 1 FROM dbo.modules section WHERE section.id=m.parent_module_id AND section.parent_module_id=p.id
               AND section.module_code='ASSET_OFFBOARDING_AUDIT' AND section.module_type='GROUP' AND section.deleted_at IS NULL)))
         OR m.module_type<>'PAGE' OR m.deleted_at IS NOT NULL OR m.is_active<>1)
        THROW 55503, 'An audit code/route collides with an archived or differently owned module. Review manually.', 1;
    IF EXISTS(SELECT 1 FROM @menus s WHERE s.reused=1 AND NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code=s.code AND route_slug=s.slug))
        THROW 55504, 'An existing Leave/Payroll audit registration is missing. Do not replace its identity.', 1;

    INSERT dbo.modules(module_code,module_name,parent_module_id,description,sort_order,is_active,module_type,route_slug,icon_key,
        supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope,created_at)
    SELECT s.code,N'Audit Trail',COALESCE(section.id,p.id),N'Read-only recorded activity with independently assigned audit viewing rights.',
        CASE WHEN section.id IS NULL THEN 990 ELSE 20 END,1,'PAGE',s.slug,'history',
        0,0,0,0,0,1,0,'COMPANY','COMPANY',@now
    FROM @menus s JOIN dbo.modules p ON p.module_code=s.parent
    LEFT JOIN dbo.modules section ON s.code='ASSET_AUDIT_TRAIL' AND section.parent_module_id=p.id
        AND section.module_code='ASSET_OFFBOARDING_AUDIT' AND section.module_type='GROUP' AND section.deleted_at IS NULL
    WHERE s.reused=0 AND NOT EXISTS(SELECT 1 FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code=s.code OR route_slug=s.slug);

    -- Align viewing capabilities, not stored grants. Existing CanViewSensitive=false remains false.
    UPDATE m SET module_name=N'Audit Trail', supports_create=0,supports_edit=0,supports_delete=0,supports_approve=0,supports_export=0,
        is_sensitive=1,workspace_scope='COMPANY',data_scope='COMPANY',updated_at=@now
    FROM dbo.modules m JOIN @menus s ON s.code=m.module_code AND s.slug=m.route_slug
    WHERE m.module_name<>N'Audit Trail' OR m.supports_create<>0 OR m.supports_edit<>0 OR m.supports_delete<>0 OR m.supports_approve<>0
        OR m.supports_export<>0 OR m.is_sensitive<>1 OR m.workspace_scope<>'COMPANY' OR m.data_scope<>'COMPANY';

    IF @permissions<>(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH, INCLUDE_NULL_VALUES)
        THROW 55505, 'Permission rows unexpectedly changed. Rolled back.', 1;
    COMMIT TRANSACTION;
    PRINT 'Seven Audit Trail registrations ready. Ordinary-user grants were NOT added or broadened; review Access Right Setup separately.';
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
