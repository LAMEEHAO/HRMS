/*
    HRMS - Dashboard Carousel Setup (230)

    1. Creates dbo.dashboard_carousel_slides (binary image storage + per-slide schedule + department audience).
    2. Registers company-scoped module DASHBOARD_CAROUSEL_SETUP ('dashboard-carousel-setup') under SYSTEM_COMPANY_ADMIN.
    3. Seeds view/create/edit/delete permissions for roles that manage company setup (SYSTEM_PARAMETER_SETUP / MODULE_SETUP / SUPER_ADMIN / HR_MANAGER).
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'HRMS' AND DB_NAME() NOT LIKE N'HRMS[_]Tests[_]%'
    THROW 57300, 'Expected HRMS or a disposable HRMS test database.', 1;

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.dashboard_carousel_slides', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.dashboard_carousel_slides (
            Id uniqueidentifier NOT NULL PRIMARY KEY,
            CompanyId bigint NOT NULL REFERENCES dbo.companies(id),
            Title nvarchar(160) NULL,
            Subtitle nvarchar(400) NULL,
            BadgeText nvarchar(40) NULL,
            Tone nvarchar(16) NOT NULL CONSTRAINT DF_dashboard_carousel_slides_Tone DEFAULT (N'brand'),
            ActionLabel nvarchar(60) NULL,
            ActionUrl nvarchar(300) NULL,
            ImageName nvarchar(180) NULL,
            ImageContentType nvarchar(64) NULL,
            ImageSize int NOT NULL CONSTRAINT DF_dashboard_carousel_slides_ImageSize DEFAULT (0),
            ImageContent varbinary(max) NULL,
            TargetDepartmentIds nvarchar(500) NULL,
            StartsAt datetimeoffset NOT NULL,
            EndsAt datetimeoffset NULL,
            SortOrder int NOT NULL CONSTRAINT DF_dashboard_carousel_slides_SortOrder DEFAULT (0),
            IsActive bit NOT NULL CONSTRAINT DF_dashboard_carousel_slides_IsActive DEFAULT (1),
            CreatedBy bigint NULL,
            CreatedAt datetimeoffset NOT NULL,
            UpdatedAt datetimeoffset NULL
        );

        CREATE INDEX IX_dashboard_carousel_slides_CompanyId_Active_Sort
            ON dbo.dashboard_carousel_slides (CompanyId, IsActive, SortOrder, CreatedAt DESC);
    END;

    DECLARE @now datetimeoffset = SYSDATETIMEOFFSET();
    DECLARE @parentId bigint =
    (
        SELECT TOP 1 id
        FROM dbo.modules
        WHERE module_code IN ('SYSTEM_COMPANY_ADMIN', 'IT_SETUP', 'SYSTEM')
          AND deleted_at IS NULL
        ORDER BY CASE module_code
            WHEN 'SYSTEM_COMPANY_ADMIN' THEN 0
            WHEN 'IT_SETUP' THEN 1
            ELSE 2
        END, id
    );

    IF @parentId IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.modules WHERE module_code = 'DASHBOARD_CAROUSEL_SETUP')
        BEGIN
            INSERT dbo.modules (
                module_code, module_name, description, parent_module_id, route_slug, module_type,
                sort_order, is_active, is_system, icon_key,
                supports_create, supports_edit, supports_delete, supports_approve, supports_export, is_sensitive,
                workspace_scope, data_scope, created_at
            )
            VALUES (
                'DASHBOARD_CAROUSEL_SETUP',
                N'Dashboard Carousel Setup',
                N'Manage company dashboard carousel banners, photos, schedules, and target audiences.',
                @parentId,
                'dashboard-carousel-setup',
                'PAGE',
                45,
                1,
                1,
                'settings',
                1,
                1,
                1,
                0,
                0,
                0,
                'COMPANY',
                'COMPANY',
                @now
            );
        END
        ELSE
        BEGIN
            UPDATE dbo.modules
            SET parent_module_id = @parentId,
                module_name = N'Dashboard Carousel Setup',
                route_slug = 'dashboard-carousel-setup',
                is_active = 1,
                deleted_at = NULL,
                supports_create = 1,
                supports_edit = 1,
                supports_delete = 1,
                workspace_scope = 'COMPANY',
                data_scope = 'COMPANY',
                updated_at = @now
            WHERE module_code = 'DASHBOARD_CAROUSEL_SETUP';
        END;

        DECLARE @carouselModuleId bigint = (SELECT id FROM dbo.modules WHERE module_code = 'DASHBOARD_CAROUSEL_SETUP');

        INSERT dbo.role_module_permissions (
            company_id, role_id, module_id,
            can_view, can_create, can_edit, can_delete, can_approve, can_export, can_view_sensitive
        )
        SELECT DISTINCT
            p.company_id,
            p.role_id,
            @carouselModuleId,
            1, 1, 1, 1, 0, 0, 0
        FROM dbo.role_module_permissions p
        JOIN dbo.modules m ON m.id = p.module_id
        WHERE p.company_id IS NOT NULL
          AND m.module_code IN ('SYSTEM_PARAMETER_SETUP', 'MODULE_SETUP', 'ANNOUNCEMENTS')
          AND (p.can_edit = 1 OR p.can_create = 1)
          AND NOT EXISTS (
              SELECT 1
              FROM dbo.role_module_permissions existing
              WHERE existing.company_id = p.company_id
                AND existing.role_id = p.role_id
                AND existing.module_id = @carouselModuleId
          );
    END;

    IF OBJECT_ID('dbo.hrms_setup_versions', 'U') IS NOT NULL
    BEGIN
        IF NOT EXISTS (SELECT 1 FROM dbo.hrms_setup_versions WHERE version_key = 'DASHBOARD_CAROUSEL_SETUP_V1')
        BEGIN
            INSERT dbo.hrms_setup_versions (version_key)
            VALUES ('DASHBOARD_CAROUSEL_SETUP_V1');
        END;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
