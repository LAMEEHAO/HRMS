/*
    HQ HRMS - remove unnecessary Employee Management section dividers.

    The four implemented pages become direct children of the EMPLOYEE top-level
    module in sidebar order. Former section groups remain stored for historical
    references but are inactive; no module or permission row is deleted.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.modules', N'U') IS NULL
    THROW 55540, 'dbo.modules is missing. Run the earlier database setup scripts first.', 1;
GO

BEGIN TRANSACTION;

DECLARE @employee_id bigint =
(
    SELECT id FROM dbo.modules
    WHERE module_code = 'EMPLOYEE' AND module_type = 'GROUP' AND deleted_at IS NULL
);

IF @employee_id IS NULL
    THROW 55541, 'The EMPLOYEE top-level module is missing.', 1;

DECLARE @pages TABLE
(
    module_code varchar(100) NOT NULL PRIMARY KEY,
    sort_order int NOT NULL
);
INSERT INTO @pages (module_code, sort_order) VALUES
    ('EMPLOYEE_LIST', 1),
    ('ADD_EMPLOYEE', 2),
    ('ASSIGNMENT_TRANSFER', 3),
    ('RESIGNATION_TERMINATION', 4);

IF EXISTS
(
    SELECT 1 FROM @pages page
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.modules module_row
        WHERE module_row.module_code = page.module_code
          AND module_row.module_type = 'PAGE'
          AND module_row.deleted_at IS NULL
    )
)
    THROW 55542, 'One or more Employee Management pages are missing.', 1;

UPDATE module_row
SET parent_module_id = @employee_id,
    sort_order = page.sort_order,
    is_active = 1,
    updated_at = sysdatetimeoffset()
FROM dbo.modules module_row
JOIN @pages page ON page.module_code = module_row.module_code
WHERE module_row.deleted_at IS NULL
  AND (module_row.parent_module_id <> @employee_id
       OR module_row.sort_order <> page.sort_order
       OR module_row.is_active = 0);

UPDATE dbo.modules
SET is_active = 0,
    updated_at = sysdatetimeoffset()
WHERE module_code IN
      ('EMP_DIRECTORY', 'EMPLOYEE_NEW_HIRE', 'EMPLOYMENT_MANAGEMENT', 'EMPLOYEE_EXIT')
  AND deleted_at IS NULL
  AND is_active = 1;

COMMIT TRANSACTION;

SELECT module_code, module_name, parent_module_id, sort_order, is_active
FROM dbo.modules
WHERE module_code IN
      ('EMPLOYEE_LIST', 'ADD_EMPLOYEE', 'ASSIGNMENT_TRANSFER', 'RESIGNATION_TERMINATION',
       'EMP_DIRECTORY', 'EMPLOYEE_NEW_HIRE', 'EMPLOYMENT_MANAGEMENT', 'EMPLOYEE_EXIT')
ORDER BY module_type, sort_order, module_code;

PRINT 'Employee Management sidebar flattened to four direct pages.';
GO
