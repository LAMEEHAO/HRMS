/* HQ HRMS - read-only verification for 033_RemoveEmployeeProfileSection.sql. */
SET NOCOUNT ON;

DECLARE @retired TABLE (module_code varchar(100) NOT NULL PRIMARY KEY, module_type varchar(20) NOT NULL);
INSERT INTO @retired (module_code, module_type) VALUES
    ('EMP_PROFILE',            'GROUP'),
    ('EMPLOYMENT_INFORMATION', 'PAGE'),
    ('PERSONAL_INFORMATION',   'PAGE'),
    ('CONTACT_INFORMATION',    'PAGE'),
    ('EMERGENCY_CONTACTS',     'PAGE'),
    ('BANK_INFORMATION',       'PAGE'),
    ('STATUTORY_INFORMATION',  'PAGE'),
    ('DEPENDANTS',             'PAGE'),
    ('DOCUMENTS',              'PAGE');

/* 033 only deactivates. The rows (and their permission history) must still exist. */
IF EXISTS
(
    SELECT 1 FROM @retired retired
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.modules module_row
        WHERE module_row.module_code = retired.module_code
          AND module_row.module_type = retired.module_type
          AND module_row.deleted_at IS NULL
    )
)
    THROW 55301, 'An Employee Profile module row is missing or soft-deleted; 033 must deactivate, never delete.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code = 'EMP_PROFILE' AND module_type = 'GROUP' AND deleted_at IS NULL AND is_active = 1
)
    THROW 55302, 'The Employee Profile group (EMP_PROFILE) is still active.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules page_row
    JOIN dbo.modules parent ON parent.id = page_row.parent_module_id
    WHERE parent.module_code = 'EMP_PROFILE'
      AND page_row.deleted_at IS NULL
      AND page_row.is_active = 1
)
    THROW 55303, 'A page under Employee Profile is still active.', 1;

/* Employee List replaces the retired pages, so it must remain reachable. */
IF NOT EXISTS
(
    SELECT 1 FROM dbo.modules page_row
    JOIN dbo.modules parent ON parent.id = page_row.parent_module_id
    WHERE page_row.module_code = 'EMPLOYEE_LIST' AND page_row.route_slug = 'employee-list'
      AND page_row.is_active = 1 AND page_row.deleted_at IS NULL
      AND parent.is_active = 1 AND parent.deleted_at IS NULL
)
    THROW 55304, 'Employee List (EMPLOYEE_LIST) and its active parent must remain reachable; it replaces Employee Profile.', 1;

/* Reports only. Permission rows are kept on purpose; they no longer show in the sidebar. */
SELECT module_row.id, module_row.module_code, module_row.module_type, module_row.route_slug,
       module_row.is_active,
       (SELECT COUNT(*) FROM dbo.role_module_permissions permission WHERE permission.module_id = module_row.id) AS kept_permission_rows
FROM dbo.modules module_row
JOIN @retired retired ON retired.module_code = module_row.module_code
ORDER BY module_row.module_type, module_row.sort_order, module_row.module_code;

PRINT 'Employee Profile section retirement verified.';
GO
