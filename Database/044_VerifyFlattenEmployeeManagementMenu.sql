/* Read-only verification for 043_FlattenEmployeeManagementMenu.sql. */
SET NOCOUNT ON;

DECLARE @employee_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMPLOYEE' AND module_type = 'GROUP' AND deleted_at IS NULL
);

IF @employee_id IS NULL
    THROW 55550, 'The EMPLOYEE top-level module is missing.', 1;

DECLARE @expected TABLE
(
    module_code varchar(100) NOT NULL PRIMARY KEY,
    route_slug varchar(150) NOT NULL,
    sort_order int NOT NULL
);
INSERT INTO @expected (module_code, route_slug, sort_order) VALUES
    ('EMPLOYEE_LIST', 'employee-list', 1),
    ('ADD_EMPLOYEE', 'add-employee', 2),
    ('ASSIGNMENT_TRANSFER', 'employment-management', 3),
    ('RESIGNATION_TERMINATION', 'employee-exit', 4);

IF EXISTS
(
    SELECT 1 FROM @expected expected
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.modules module_row
        WHERE module_row.module_code = expected.module_code
          AND module_row.route_slug = expected.route_slug
          AND module_row.parent_module_id = @employee_id
          AND module_row.sort_order = expected.sort_order
          AND module_row.module_type = 'PAGE'
          AND module_row.is_active = 1
          AND module_row.deleted_at IS NULL
    )
)
    THROW 55551, 'The Employee Management pages are not flattened or ordered correctly.', 1;

IF EXISTS
(
    SELECT 1 FROM dbo.modules
    WHERE module_code IN
          ('EMP_DIRECTORY', 'EMPLOYEE_NEW_HIRE', 'EMPLOYMENT_MANAGEMENT', 'EMPLOYEE_EXIT')
      AND deleted_at IS NULL
      AND is_active = 1
)
    THROW 55552, 'One or more obsolete Employee Management section groups are still active.', 1;

SELECT module_row.module_code, module_row.module_name, module_row.route_slug,
       module_row.sort_order, module_row.is_active
FROM dbo.modules module_row
JOIN @expected expected ON expected.module_code = module_row.module_code
ORDER BY module_row.sort_order;

PRINT 'Flattened Employee Management menu verified.';
GO
