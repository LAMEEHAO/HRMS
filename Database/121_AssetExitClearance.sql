/* Additive, manual deployment only. Not run by application startup.
   In the same approved connection:
   EXEC sys.sp_set_session_context @key=N'ApproveAssetExitClearance', @value=1;
   No accounts, roles, grants, employee exits, assets, payroll or audit history are changed.
   Platform administrators see the active menu through their existing permissions.
   Delegate ordinary-user access explicitly in Access Right Setup after deployment. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF ISNULL(TRY_CONVERT(bit,SESSION_CONTEXT(N'ApproveAssetExitClearance')),0)<>1
    THROW 55600,'Explicit Asset Exit Clearance deployment approval is required.',1;
IF DB_NAME()<>N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 55601,'Unexpected database. Verify the deployment target.',1;
IF OBJECT_ID('dbo.employee_exits','U') IS NULL OR OBJECT_ID('dbo.asset_assignments','U') IS NULL
    THROW 55602,'Existing employee exit and asset schemas are required.',1;
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @permissions nvarchar(max)=(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES);
    DECLARE @parent bigint;
    IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='ASSET_MANAGEMENT' AND module_type='GROUP' AND is_active=1 AND deleted_at IS NULL)<>1
        THROW 55603,'An active unique Asset Management parent is required.',1;
    SELECT @parent=id FROM dbo.modules WHERE module_code='ASSET_MANAGEMENT';
    DECLARE @section bigint=(SELECT id FROM dbo.modules WHERE parent_module_id=@parent
        AND module_code='ASSET_OFFBOARDING_AUDIT' AND module_type='GROUP' AND deleted_at IS NULL);
    IF (SELECT COUNT(*) FROM dbo.modules WITH(UPDLOCK,HOLDLOCK) WHERE module_code='ASSET_EXIT_CLEARANCE' OR route_slug='asset-exit-clearance')>1
        THROW 55604,'Conflicting Exit Clearance menu registrations exist.',1;
    IF EXISTS(SELECT 1 FROM dbo.modules WHERE (module_code='ASSET_EXIT_CLEARANCE' OR route_slug='asset-exit-clearance') AND
        (module_code<>'ASSET_EXIT_CLEARANCE' OR ISNULL(route_slug,'')<>'asset-exit-clearance' OR
         ISNULL(parent_module_id,0) NOT IN (@parent, COALESCE(@section,@parent)) OR
         module_type<>'PAGE' OR is_active<>1 OR deleted_at IS NOT NULL OR supports_create<>1 OR supports_edit<>1 OR supports_approve<>1 OR
         supports_delete<>0 OR supports_export<>0 OR workspace_scope<>'COMPANY' OR data_scope<>'COMPANY'))
        THROW 55605,'Existing clearance registration has unexpected ownership or capabilities. Review manually.',1;
    IF OBJECT_ID('dbo.asset_exit_clearances','U') IS NULL
    BEGIN
        CREATE TABLE dbo.asset_exit_clearances (
            id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_asset_exit_clearances PRIMARY KEY,
            company_id bigint NOT NULL CONSTRAINT FK_clearance_company REFERENCES dbo.companies(id),
            employee_exit_id bigint NOT NULL CONSTRAINT FK_clearance_exit REFERENCES dbo.employee_exits(id),
            status nvarchar(20) NOT NULL,
            created_at datetimeoffset NOT NULL,
            created_by bigint NOT NULL CONSTRAINT FK_clearance_creator REFERENCES dbo.users(id),
            updated_at datetimeoffset NOT NULL,
            completed_at datetimeoffset NULL,
            completed_by bigint NULL CONSTRAINT FK_clearance_completer REFERENCES dbo.users(id),
            completion_note nvarchar(2000) NULL,
            completed_exit_version varbinary(8) NULL,
            row_version rowversion NOT NULL,
            CONSTRAINT UX_clearance_exit UNIQUE(employee_exit_id),
            CONSTRAINT CK_clearance_status CHECK(status IN('OPEN','COMPLETED')),
            CONSTRAINT CK_clearance_completion CHECK((status='OPEN' AND completed_at IS NULL AND completed_by IS NULL AND completed_exit_version IS NULL) OR
                (status='COMPLETED' AND completed_at IS NOT NULL AND completed_by IS NOT NULL AND completed_exit_version IS NOT NULL AND DATALENGTH(completed_exit_version)=8 AND completion_note IS NOT NULL AND LEN(completion_note)>0))
        );
    END;
    IF OBJECT_ID('dbo.asset_exit_clearance_items','U') IS NULL
    BEGIN
        CREATE TABLE dbo.asset_exit_clearance_items (
            id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_asset_exit_clearance_items PRIMARY KEY,
            clearance_id bigint NOT NULL CONSTRAINT FK_clearance_item_case REFERENCES dbo.asset_exit_clearances(id),
            assignment_id bigint NOT NULL CONSTRAINT FK_clearance_item_assignment REFERENCES dbo.asset_assignments(id),
            resolution nvarchar(20) NOT NULL,
            notes nvarchar(2000) NULL,
            reviewed_by bigint NULL CONSTRAINT FK_clearance_item_reviewer REFERENCES dbo.users(id),
            reviewed_at datetimeoffset NULL,
            row_version rowversion NOT NULL,
            CONSTRAINT UX_clearance_assignment UNIQUE(clearance_id,assignment_id),
            CONSTRAINT CK_clearance_resolution CHECK(resolution IN('PENDING','RETURNED','DAMAGED','MISSING','WAIVED','RESOLVED')),
            CONSTRAINT CK_clearance_review CHECK((resolution IN('WAIVED','RESOLVED') AND reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL AND notes IS NOT NULL AND LEN(notes)>0)
                OR (resolution NOT IN('WAIVED','RESOLVED') AND reviewed_by IS NULL AND reviewed_at IS NULL))
        );
    END;
    IF COL_LENGTH('dbo.asset_exit_clearances','completed_exit_version') IS NULL OR COL_LENGTH('dbo.asset_exit_clearance_items','resolution') IS NULL
        THROW 55606,'Existing clearance tables do not match the expected schema.',1;
    IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id IN(OBJECT_ID('dbo.asset_exit_clearances'),OBJECT_ID('dbo.asset_exit_clearance_items')) AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>7
        THROW 55608,'Expected seven enabled, trusted, non-cascading clearance relationships.',1;
    IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id IN(OBJECT_ID('dbo.asset_exit_clearances'),OBJECT_ID('dbo.asset_exit_clearance_items')) AND is_disabled=0 AND is_not_trusted=0)<>4
        THROW 55609,'Clearance status/review integrity constraints are missing. Review existing schema.',1;
    IF NOT EXISTS(SELECT 1 FROM dbo.modules WHERE module_code='ASSET_EXIT_CLEARANCE')
        INSERT dbo.modules(module_code,module_name,parent_module_id,description,sort_order,is_active,module_type,route_slug,icon_key,
            supports_create,supports_edit,supports_delete,supports_approve,supports_export,is_sensitive,is_system,workspace_scope,data_scope,created_at)
        VALUES('ASSET_EXIT_CLEARANCE',N'Exit Clearance',COALESCE(@section,@parent),N'Employee asset returns and authorized departure clearance.',CASE WHEN @section IS NULL THEN 70 ELSE 10 END,1,'PAGE','asset-exit-clearance','clipboard-check',
            1,1,0,1,0,0,0,'COMPANY','COMPANY',SYSDATETIMEOFFSET());
    IF @permissions<>(SELECT * FROM dbo.role_module_permissions ORDER BY id FOR JSON PATH,INCLUDE_NULL_VALUES)
        THROW 55607,'Existing permissions changed unexpectedly. Rolled back.',1;
    COMMIT TRANSACTION;
    PRINT 'Exit Clearance schema and menu ready. Existing permissions and business records preserved.';
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
