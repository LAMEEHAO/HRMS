/* Read-only verification for Module Setup, Access Right Setup and sidebar alignment. */
SET NOCOUNT ON;

DECLARE @retired TABLE (module_code varchar(100) NOT NULL PRIMARY KEY);
INSERT INTO @retired (module_code) VALUES
    ('EMP_PROFILE'), ('EMPLOYMENT_INFORMATION'), ('PERSONAL_INFORMATION'),
    ('CONTACT_INFORMATION'), ('EMERGENCY_CONTACTS'), ('BANK_INFORMATION'),
    ('STATUTORY_INFORMATION'), ('DEPENDANTS'), ('DOCUMENTS'),
    ('PROMOTION'), ('DEPT_POSITION_CHANGE'), ('ASSIGNMENT_HISTORY'),
    ('EXIT_DETAILS'), ('CLEARANCE'), ('EMP_DIRECTORY'),
    ('EMPLOYEE_NEW_HIRE'), ('EMPLOYMENT_MANAGEMENT'), ('EMPLOYEE_EXIT');

IF EXISTS
(
    SELECT 1
    FROM dbo.modules module_row
    JOIN @retired retired ON retired.module_code = module_row.module_code
    WHERE module_row.deleted_at IS NULL OR module_row.is_active = 1
)
    THROW 55570, 'A retired module is still available to Module Setup or the sidebar.', 1;

IF EXISTS
(
    SELECT 1
    FROM dbo.role_module_permissions permission
    JOIN dbo.modules module_row ON module_row.id = permission.module_id
    JOIN @retired retired ON retired.module_code = module_row.module_code
)
    THROW 55571, 'A retired module still has assignable access-right rows.', 1;

DECLARE @employee_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMPLOYEE' AND module_type = 'GROUP'
      AND is_active = 1 AND deleted_at IS NULL
);

IF @employee_id IS NULL
    THROW 55572, 'The active Employee Management module is missing.', 1;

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
    THROW 55573, 'The Employee Management catalogue does not match the four sidebar pages.', 1;

IF EXISTS
(
    SELECT route_slug
    FROM dbo.modules
    WHERE module_type = 'PAGE' AND route_slug IS NOT NULL
      AND is_active = 1 AND deleted_at IS NULL
    GROUP BY route_slug
    HAVING COUNT(*) > 1
)
    THROW 55574, 'Two active pages use the same sidebar route.', 1;

SELECT module_row.module_code, module_row.module_name, module_row.route_slug,
       module_row.sort_order, module_row.is_active
FROM dbo.modules module_row
JOIN @expected expected ON expected.module_code = module_row.module_code
ORDER BY module_row.sort_order;

PRINT 'Module Setup, Access Right Setup and sidebar catalogue alignment verified.';
GO
